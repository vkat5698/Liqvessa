using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Xml;
using System.Xml.Linq;

namespace Liqvessa.Runtime;

public sealed record StartupState(bool Enabled, string? Executable = null);

public sealed class StartupRegistration
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
    private const int TaskNotFound = unchecked((int)0x80070002);
    private readonly string appDirectory;
    private readonly string agentPath;
    private readonly string taskName;

    public StartupRegistration(string? appDirectory = null, string? taskName = null)
    {
        this.appDirectory = Path.GetFullPath(appDirectory ?? AppContext.BaseDirectory);
        agentPath = Path.Combine(this.appDirectory, "Liqvessa.Agent.exe");
        this.taskName = taskName ?? DefaultTaskName;
        // Only a leaf in the root folder: never interpret a supplied name as a path or pattern.
        if (string.IsNullOrWhiteSpace(this.taskName) || this.taskName != this.taskName.Trim() ||
            this.taskName is "." or ".." || this.taskName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("Task name must be a single root-folder name.", nameof(taskName));
    }

    public static string DefaultTaskName => "AurelisStudio-Agent-" + CurrentSid();

    /// <summary>Reads configured startup, not whether an agent process is currently running.</summary>
    public Task<StartupState> ReadAsync() => Task.Run(() => InTaskFolder(folder =>
    {
        object? taskObject = null;
        try
        {
            // .NET may map this COM HRESULT to FileNotFoundException. Match the code,
            // not the exception type. Connection, access and XML retrieval failures propagate.
            try { taskObject = folder.GetTask(taskName); }
            catch (Exception error) when (error.HResult == TaskNotFound) { return new StartupState(false); }
            dynamic task = taskObject;
            bool enabled = task.Enabled;
            var state = ParseXml((string)task.Xml, appDirectory);
            return state with { Enabled = enabled && state.Enabled };
        }
        finally { Release(taskObject); }
    }));

    /// <summary>Registers at interactive logon, or removes only this instance's exact task.</summary>
    public Task SetAsync(bool enabled) => Task.Run(() =>
    {
        if (enabled && !File.Exists(agentPath))
            throw new FileNotFoundException("Agent executable is missing.", agentPath);

        InTaskFolder(folder =>
        {
            if (!enabled)
            {
                try { folder.DeleteTask(taskName, 0); }
                catch (Exception error) when (error.HResult == TaskNotFound) { }
            }
            else
            {
                object? task = null;
                try
                {
                    // TASK_CREATE_OR_UPDATE | TASK_IGNORE_REGISTRATION_TRIGGERS;
                    // TASK_LOGON_INTERACTIVE_TOKEN. No password, custom ACL, or Run call.
                    string sid = CurrentSid();
                    task = folder.RegisterTask(taskName, BuildXml(sid, agentPath, appDirectory),
                        6 | 32, sid, null, 3, null);
                }
                finally { Release(task); }
            }
            return true;
        });
    });

    /// <summary>Pure XML builder shared with installation code; paths must be absolute.</summary>
    public static string BuildXml(string sid, string agentPath, string workingDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sid);
        RequireAbsolute(agentPath, nameof(agentPath));
        RequireAbsolute(workingDirectory, nameof(workingDirectory));
        XElement Element(string name, object value) => new(Ns + name, value);
        return new XDocument(new XElement(Ns + "Task", new XAttribute("version", "1.2"),
            new XElement(Ns + "Triggers",
                new XElement(Ns + "LogonTrigger", Element("Enabled", true), Element("UserId", sid))),
            new XElement(Ns + "Principals",
                new XElement(Ns + "Principal", new XAttribute("id", "CurrentUser"),
                    Element("UserId", sid), Element("LogonType", "InteractiveToken"),
                    Element("RunLevel", "LeastPrivilege"))),
            new XElement(Ns + "Settings",
                Element("MultipleInstancesPolicy", "IgnoreNew"),
                Element("DisallowStartIfOnBatteries", false), Element("StopIfGoingOnBatteries", false),
                Element("AllowStartOnDemand", true), Element("RunOnlyIfNetworkAvailable", false),
                Element("Enabled", true), Element("RunOnlyIfIdle", false),
                Element("ExecutionTimeLimit", "PT0S"), Element("Priority", 4)),
            new XElement(Ns + "Actions", new XAttribute("Context", "CurrentUser"),
                new XElement(Ns + "Exec", Element("Command", agentPath),
                    Element("Arguments", "--bootstrap"), Element("WorkingDirectory", workingDirectory)))))
            .ToString();
    }

    /// <summary>
    /// Pure, conservative status parser. Invalid/ambiguous XML and legacy --serve return false.
    /// Executable preserves a readable configured command even when startup is disabled or stale.
    /// </summary>
    public static StartupState ParseXml(string? xml, string appDirectory)
    {
        string expectedDirectory = Path.GetFullPath(appDirectory);
        string expectedAgent = Path.Combine(expectedDirectory, "Liqvessa.Agent.exe");
        if (string.IsNullOrWhiteSpace(xml)) return new(false);
        try
        {
            using var input = new StringReader(xml);
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1_048_576
            });
            var root = XDocument.Load(reader).Root;
            if (root?.Name != Ns + "Task") return new(false);
            var actions = One(root, "Actions");
            var exec = One(actions, "Exec");
            string? command = Text(exec, "Command");
            var settings = One(root, "Settings");
            var triggers = One(root, "Triggers");
            bool enabledLogon = triggers?.Elements(Ns + "LogonTrigger").Any(trigger =>
                !trigger.Elements(Ns + "Enabled").Any() || True(Text(trigger, "Enabled"))) == true;
            // Scheduler omits default values when exporting XML and may resolve trigger
            // SIDs to account names. Require an enabled logon trigger without comparing SID
            // text with BuildXml. Task/trigger Enabled default to true per the Scheduler schema.
            bool enabled = enabledLogon && settings is not null &&
                (!settings.Elements(Ns + "Enabled").Any() || True(Text(settings, "Enabled"))) &&
                actions?.Elements().Count() == 1 && exec is not null &&
                SamePath(command, expectedAgent) && Text(exec, "Arguments")?.Trim() == "--bootstrap" &&
                SamePath(Text(exec, "WorkingDirectory"), expectedDirectory);
            return new(enabled, command);
        }
        catch (XmlException) { return new(false); }
    }

    private static XElement? One(XElement? parent, string name)
    {
        var elements = parent?.Elements(Ns + name).ToArray();
        return elements is { Length: 1 } ? elements[0] : null;
    }

    private static string? Text(XElement? parent, string name)
    {
        var element = One(parent, name);
        return element is { HasElements: false } ? element.Value : null;
    }

    private static bool True(string? value) => value?.Trim() is "true" or "1";

    private static bool SamePath(string? actual, string expected)
    {
        if (string.IsNullOrWhiteSpace(actual) || !Path.IsPathFullyQualified(actual)) return false;
        try
        {
            return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(actual)),
                Path.TrimEndingDirectorySeparator(expected), StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
        catch (NotSupportedException) { return false; }
        catch (PathTooLongException) { return false; }
    }

    private static void RequireAbsolute(string path, string parameter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path, parameter);
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Path must be absolute.", parameter);
    }

    private static string CurrentSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? throw new InvalidOperationException("Current user has no SID.");
    }

    private static T InTaskFolder<T>(Func<dynamic, T> action)
    {
        object? serviceObject = null, folderObject = null;
        try
        {
            serviceObject = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
            dynamic service = serviceObject;
            service.Connect();
            folderObject = service.GetFolder(@"\");
            return action(folderObject);
        }
        finally { Release(folderObject); Release(serviceObject); }
    }

    private static void Release(object? value)
    {
        if (value is not null && Marshal.IsComObject(value)) Marshal.FinalReleaseComObject(value);
    }
}
