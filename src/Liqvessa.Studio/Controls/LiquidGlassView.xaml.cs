using System.Numerics;
using System.Text.Json;
using Liqvessa.Core;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.Graphics.DirectX;
using Windows.UI;

namespace Liqvessa.Studio.Controls;

public sealed partial class LiquidGlassView : UserControl
{
    private GlassSettings settings = new();
    private readonly Dictionary<(int Width, int Height, int Radius), CanvasBitmap> maps = [];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private Vector2 center = new(0.5f, 0.48f);
    private Vector2 light = new(0.28f, 0.14f);
    private Vector2 dragOffset;
    private bool dragging, ready, active = true;
    private float phase;
    private string language = "ru";
    private float shellWidth = 560;
    private float shellOpacity = 0.85f;
    public string Mode { get; set; } = "glass";
    public event EventHandler? Ready;

    public LiquidGlassView()
    {
        InitializeComponent();
        timer.Tick += (_, _) => { phase += 0.018f; Surface.Invalidate(); };
        Loaded += (_, _) => UpdateTimer();
        Unloaded += (_, _) => timer.Stop();
    }

    public void Configure(GlassSettings value, string locale, bool isActive, float previewWidth = 560, float previewOpacity = 85)
    {
        settings = value;
        AtelierModes.Visibility = Mode == "shell" ? Visibility.Collapsed : Visibility.Visible;
        language = locale;
        active = isActive;
        shellWidth = previewWidth;
        shellOpacity = Math.Clamp(previewOpacity / 100, 0.2f, 1);
        UpdateTimer();
        if (ready) Surface.Invalidate();
    }

    public void SetActive(bool value) { active = value; UpdateTimer(); }
    public void CenterGlass() { center = new(0.5f, 0.48f); Surface.Invalidate(); }
    private void UpdateTimer()
    {
        if (IsLoaded && active && settings.Animate) timer.Start(); else timer.Stop();
    }

    private void OnCreateResources(CanvasControl sender, CanvasCreateResourcesEventArgs args)
    {
        foreach (var map in maps.Values) map.Dispose();
        maps.Clear();
        ready = true;
    }
    private void OnSizeChanged(object sender, SizeChangedEventArgs args) { if (ready) Surface.Invalidate(); }

    private Rect Card(float width, float height)
    {
        if (Mode != "shell") return AtelierLens(width, height);
        float cardWidth = Math.Min(Mode == "shell" ? shellWidth * 0.56f : 350, width * 0.74f);
        float cardHeight = Mode == "shell" ? 285 : 240;
        return new(center.X * width - cardWidth / 2, center.Y * height - cardHeight / 2, cardWidth, cardHeight);
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(Surface);
        var card = Card((float)Surface.ActualWidth, (float)Surface.ActualHeight);
        if (!card.Contains(point.Position)) return;
        dragging = true;
        dragOffset = new((float)(point.Position.X - card.X - card.Width / 2), (float)(point.Position.Y - card.Y - card.Height / 2));
        Surface.CapturePointer(args.Pointer);
        args.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs args)
    {
        float width = (float)Surface.ActualWidth, height = (float)Surface.ActualHeight;
        if (width < 1 || height < 1) return;
        var point = args.GetCurrentPoint(Surface).Position;
        light = new((float)point.X / width, (float)point.Y / height);
        if (dragging)
        {
            center = new(Math.Clamp(((float)point.X - dragOffset.X) / width, 0.35f, 0.65f),
                Math.Clamp(((float)point.Y - dragOffset.Y) / height, 0.34f, 0.63f));
        }
        Surface.Invalidate();
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs args)
    {
        dragging = false;
        Surface.ReleasePointerCapture(args.Pointer);
    }

    private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        try
        {
            float width = (float)sender.ActualWidth, height = (float)sender.ActualHeight;
            if (Mode == "shell" ? width < 32 || height < 32 : width < 96 || height < 150) return;
            using var scene = Mode == "shell" ? CreateScene(sender, width, height) : CreateAtelierScene(sender, width, height);
            if (Mode == "shell") Render(args.DrawingSession, scene, width, height, settings);
            else RenderAtelier(args.DrawingSession, scene, width, height, settings, atelierRegular, false);
            if (!hasDrawn) { hasDrawn = true; Ready?.Invoke(this, EventArgs.Empty); }
        }
        catch (Exception error)
        {
            timer.Stop();
            ErrorText.Text = "Glass renderer unavailable / Стекло недоступно\n" + error.Message;
            ErrorPanel.Visibility = Visibility.Visible;
        }
    }
    private bool hasDrawn;

    private CanvasRenderTarget CreateScene(ICanvasResourceCreator creator, float width, float height)
    {
        var scene = new CanvasRenderTarget(creator, width, height, 96);
        using var drawing = scene.CreateDrawingSession();
        var palette = settings.Scene switch
        {
            1 => new[] { Hex(0x241334), Hex(0xF88A5E), Hex(0xEA4E91), Hex(0x9475E8) },
            2 => new[] { Hex(0x152D37), Hex(0xA6E9E0), Hex(0x4D92A7), Hex(0xD1D9D4) },
            _ => new[] { Hex(0x171F48), Hex(0x2CD8DE), Hex(0x8074FF), Hex(0xEF80B5) }
        };
        drawing.Clear(palette[0]);
        using var blobs = new CanvasCommandList(creator);
        using (var background = blobs.CreateDrawingSession())
        {
            background.FillEllipse(width * (0.26f + MathF.Sin(phase) * 0.035f), height * 0.35f, width * 0.48f, height * 0.6f, palette[1]);
            background.FillEllipse(width * 0.79f, height * (0.3f + MathF.Cos(phase) * 0.06f), width * 0.45f, height * 0.65f, palette[2]);
            background.FillEllipse(width * 0.6f, height * 0.99f, width * 0.7f, height * 0.47f, palette[3]);
        }
        using var blur = new GaussianBlurEffect { Source = blobs, BlurAmount = 55, BorderMode = EffectBorderMode.Hard };
        drawing.DrawImage(blur);
        for (int index = 0; index < 5; ++index)
        {
            using var path = new CanvasPathBuilder(creator);
            float offset = index * 31;
            path.BeginFigure(-80, height * 0.3f + offset);
            path.AddCubicBezier(new(width * 0.28f, height * 0.8f + offset), new(width * 0.53f, -height * 0.28f + offset), new(width + 80, height * 0.62f + offset));
            path.EndFigure(CanvasFigureLoop.Open);
            using var geometry = CanvasGeometry.CreatePath(path);
            drawing.DrawGeometry(geometry, Color.FromArgb((byte)(80 - index * 10), 245, 255, 255), index == 0 ? 3 : 1);
        }
        using var label = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 11 };
        drawing.DrawText(Mode == "shell" ? "L I Q V E S S A   /   S H E L L   C O N C E P T" : "L I Q V E S S A   /   L I V I N G   M A T E R I A L S", new Vector2(26, 24), Color.FromArgb(205, 250, 255, 255), label);
        return scene;
    }

    private CanvasBitmap NormalMap(ICanvasResourceCreator creator, Rect rectangle, float radius)
    {
        var key = ((int)rectangle.Width, (int)rectangle.Height, (int)radius);
        if (!maps.TryGetValue(key, out var map))
        {
            if (maps.Count >= 12) { foreach (var old in maps.Values) old.Dispose(); maps.Clear(); }
            map = CanvasBitmap.CreateFromBytes(creator, GlassOptics.CreateNormalMap(key.Item1, key.Item2, radius),
                key.Item1, key.Item2, DirectXPixelFormat.B8G8R8A8UIntNormalized, 96, CanvasAlphaMode.Premultiplied);
            maps.Add(key, map);
        }
        return map;
    }

    private void DrawGlass(CanvasDrawingSession drawing, CanvasRenderTarget scene, Rect rectangle, float radius, GlassSettings material, float width, float height)
    {
        using var shape = CanvasGeometry.CreateRoundedRectangle(drawing, rectangle, radius, radius);
        using var mask = new CanvasCommandList(drawing);
        using (var shadowDrawing = mask.CreateDrawingSession()) shadowDrawing.FillGeometry(shape, Microsoft.UI.Colors.White);
        using var shadow = new ShadowEffect { Source = mask, BlurAmount = 16, ShadowColor = Color.FromArgb(105, 8, 12, 34) };
        drawing.DrawImage(shadow, 0, 12);
        using (drawing.CreateLayer(1, shape))
        {
            if (material.Enabled)
            {
                using var blurred = new GaussianBlurEffect { Source = scene, BlurAmount = (float)material.Blur, BorderMode = EffectBorderMode.Hard };
                using var saturated = new SaturationEffect { Source = blurred, Saturation = 1.17f };
                using var mapTransform = new Transform2DEffect { Source = NormalMap(drawing, rectangle, radius), TransformMatrix = Matrix3x2.CreateTranslation((float)rectangle.X, (float)rectangle.Y) };
                using var displaced = new DisplacementMapEffect
                {
                    Source = saturated, Displacement = mapTransform, Amount = (float)material.Refraction,
                    XChannelSelect = EffectChannelSelect.Red, YChannelSelect = EffectChannelSelect.Green
                };
                drawing.DrawImage(displaced);
                drawing.FillGeometry(shape, Color.FromArgb((byte)(material.Tint * 2.55), 235, 244, 255));
                using var sheen = new CanvasLinearGradientBrush(drawing, [
                    new CanvasGradientStop { Position = 0, Color = Color.FromArgb(54, 255, 255, 255) },
                    new CanvasGradientStop { Position = 0.42f, Color = Color.FromArgb(3, 255, 255, 255) },
                    new CanvasGradientStop { Position = 1, Color = Color.FromArgb(26, 28, 40, 88) }
                ]) { StartPoint = new((float)rectangle.X, (float)rectangle.Y), EndPoint = new((float)rectangle.Right, (float)rectangle.Bottom) };
                drawing.FillGeometry(shape, sheen);
                using var highlight = new CanvasRadialGradientBrush(drawing,
                    Color.FromArgb((byte)(material.Shine * 1.55), 255, 255, 255), Color.FromArgb(0, 255, 255, 255))
                { Center = new(light.X * width, light.Y * height), RadiusX = 180, RadiusY = 125 };
                drawing.FillGeometry(shape, highlight);
            }
            else drawing.FillGeometry(shape, Hex(0x222C46));
        }
        using var edge = new CanvasLinearGradientBrush(drawing, [
            new CanvasGradientStop { Position = 0, Color = Color.FromArgb((byte)(55 + material.Shine * 1.7), 255, 255, 255) },
            new CanvasGradientStop { Position = 0.46f, Color = Color.FromArgb(26, 255, 255, 255) },
            new CanvasGradientStop { Position = 1, Color = Color.FromArgb(165, 210, 232, 255) }
        ]) { StartPoint = new((float)rectangle.X, (float)rectangle.Y), EndPoint = new((float)rectangle.Right, (float)rectangle.Bottom) };
        drawing.DrawRoundedRectangle(rectangle, radius, radius, edge, 1.6f);
        var inner = new Rect(rectangle.X + 2.2, rectangle.Y + 2.2, rectangle.Width - 4.4, rectangle.Height - 4.4);
        drawing.DrawRoundedRectangle(inner, Math.Max(1, radius - 2), Math.Max(1, radius - 2), Color.FromArgb(38, 255, 255, 255), 0.8f);
    }

    private void Render(CanvasDrawingSession drawing, CanvasRenderTarget scene, float width, float height, GlassSettings material)
    {
        drawing.DrawImage(scene);
        var card = Card(width, height);
        DrawGlass(drawing, scene, card, (float)material.Radius, material, width, height);
        using var title = new CanvasTextFormat { FontFamily = "Segoe UI Variable Display", FontSize = 49, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        using var small = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 13 };
        if (Mode == "shell")
        {
            using var heading = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 23, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
            drawing.DrawText(language == "ru" ? "Пуск" : "Start", new Vector2((float)card.X + 26, (float)card.Y + 22), Microsoft.UI.Colors.White, heading);
            using var apps = new CanvasTextFormat { FontFamily = "Segoe MDL2 Assets", FontSize = 26, HorizontalAlignment = CanvasHorizontalAlignment.Center };
            using var captions = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 10, HorizontalAlignment = CanvasHorizontalAlignment.Center };
            string[] names = language == "ru" ? ["Файлы", "Studio", "Почта", "Заметки", "Музыка", "Фото"] : ["Files", "Studio", "Mail", "Notes", "Music", "Photos"];
            string[] symbols = ["\uE8B7", "\uE790", "\uE715", "\uE70B", "\uE8D6", "\uE91B"];
            for (int index = 0; index < 6; ++index)
            {
                float cellWidth = (float)(card.Width - 28) / 3;
                var cell = new Rect(card.X + 14 + (index % 3) * cellWidth, card.Y + 88 + (index / 3) * 84, cellWidth, 42);
                drawing.DrawText(symbols[index], cell, Microsoft.UI.Colors.White, apps);
                drawing.DrawText(names[index], new Rect(cell.X, cell.Y + 37, cell.Width, 24), Microsoft.UI.Colors.White, captions);
            }
        }
        else
        {
            drawing.DrawText("Liquid\nGlass.", new Vector2((float)card.X + 28, (float)card.Y + 30), Microsoft.UI.Colors.White, title);
            drawing.DrawText(language == "ru" ? "Свет. Глубина. Движение." : "Light. Depth. Motion.", new Vector2((float)card.X + 30, (float)card.Bottom - 42), Color.FromArgb(225, 255, 255, 255), small);
        }
        float dockWidth = Math.Min(330, width * 0.74f);
        var dock = new Rect((width - dockWidth) / 2, height - 99, dockWidth, 62);
        using (drawing.CreateLayer(Mode == "shell" ? shellOpacity : 1))
        {
            DrawGlass(drawing, scene, dock, 31, material with { Refraction = material.Refraction * 0.65 }, width, height);
            using var icons = new CanvasTextFormat { FontFamily = "Segoe MDL2 Assets", FontSize = 23, HorizontalAlignment = CanvasHorizontalAlignment.Center, VerticalAlignment = CanvasVerticalAlignment.Center };
            string[] glyphs = ["\uE80F", "\uE721", "\uE713", "\uE8A7"];
            for (int index = 0; index < glyphs.Length; ++index)
                drawing.DrawText(glyphs[index], new Rect(dock.X + index * dock.Width / 4, dock.Y, dock.Width / 4, dock.Height), Microsoft.UI.Colors.White, icons);
        }
        using var hint = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 11, HorizontalAlignment = CanvasHorizontalAlignment.Center };
        drawing.DrawText(language == "ru" ? "Перетащите стекло · двигайте курсор для бликов" : "Drag the glass · move the pointer to shift the light",
            new Rect(16, height - 25, width - 32, 20), Color.FromArgb(210, 255, 255, 255), hint);
    }

    public async Task<string> RunDiagnosticsAsync(string directory)
    {
        if (Mode != "shell") return await RunAtelierDiagnostics(directory);
        Directory.CreateDirectory(directory);
        const float width = 760, height = 520;
        using var scene = CreateScene(Surface, width, height);
        using var full = new CanvasRenderTarget(Surface, width, height, 96);
        using (var drawing = full.CreateDrawingSession()) Render(drawing, scene, width, height, settings);
        using var flat = new CanvasRenderTarget(Surface, width, height, 96);
        using (var drawing = flat.CreateDrawingSession()) Render(drawing, scene, width, height, settings with { Enabled = false });
        using var noRefraction = new CanvasRenderTarget(Surface, width, height, 96);
        using (var drawing = noRefraction.CreateDrawingSession()) Render(drawing, scene, width, height, settings with { Refraction = 0 });
        using var noBlur = new CanvasRenderTarget(Surface, width, height, 96);
        using (var drawing = noBlur.CreateDrawingSession()) Render(drawing, scene, width, height, settings with { Blur = 0 });
        long materialDifference = Difference(full.GetPixelBytes(), flat.GetPixelBytes());
        long refractionDifference = Difference(full.GetPixelBytes(), noRefraction.GetPixelBytes());
        long blurDifference = Difference(full.GetPixelBytes(), noBlur.GetPixelBytes());
        await full.SaveAsync(Path.Combine(directory, "liquid-glass.png"), CanvasBitmapFileFormat.Png);
        await flat.SaveAsync(Path.Combine(directory, "glass-disabled.png"), CanvasBitmapFileFormat.Png);
        await noRefraction.SaveAsync(Path.Combine(directory, "refraction-zero.png"), CanvasBitmapFileFormat.Png);
        bool ok = materialDifference > 100000 && refractionDifference > 10000 && blurDifference > 1000;
        string report = JsonSerializer.Serialize(new { ok, materialDifference, refractionDifference, blurDifference, renderer = "Win2D / Direct2D DisplacementMapEffect", settings }, ProfileStore.Json);
        ProfileStore.AtomicWrite(Path.Combine(directory, "render-check.json"), report);
        return ok ? "Glass render checks passed / Проверки рендера стекла пройдены" : "Glass render checks FAILED / Проверки рендера не пройдены";
    }

    private static long Difference(byte[] first, byte[] second)
    {
        long total = 0;
        for (int index = 0; index < first.Length; index += 4)
            total += Math.Abs(first[index] - second[index]) + Math.Abs(first[index + 1] - second[index + 1]) + Math.Abs(first[index + 2] - second[index + 2]);
        return total;
    }

    private static Color Hex(uint rgb) => Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}
