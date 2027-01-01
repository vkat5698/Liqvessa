namespace Liqvessa.Runtime;

public static class StartupRegistrationContext
{
    // Installer/OS checks get an exact, disposable task name. Never redirect
    // normal application startup registration from an unguarded environment value.
    private static string? TestTaskName
    {
        get
        {
            string? value=Environment.GetEnvironmentVariable("AURELIS_STARTUP_TEST_TASK");
            return Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED")=="1"&&
                !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AURELIS_DATA_DIR"))&&
                value?.StartsWith("AurelisStudio-Test-",StringComparison.Ordinal)==true?value:null;
        }
    }
    public static bool FakeUi=>Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED")=="1"&&TestTaskName is null;
    public static StartupRegistration Create(){
        var task=TestTaskName;
        if(Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED")=="1"&&task is null)
            throw new InvalidOperationException("Isolated startup commands require an explicit AurelisStudio-Test- task name.");
        return new(taskName:task);
    }
}
