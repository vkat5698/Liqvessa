
using System;
using Liqvessa.Core;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.UI.ViewManagement;

namespace Liqvessa.Studio;

public sealed partial class MainWindow
{
    private StudioAppearanceController? studioAppearance;
    private UISettings? studioSystemColors;
    private AccessibilitySettings? studioAccessibility;
    private DispatcherQueue? studioThemeDispatcher;
    private bool syncingStudioChoice;

    private void InitializeStudioAppearance()
    {
        studioThemeDispatcher = Root.DispatcherQueue;
        studioAppearance = new StudioAppearanceController(ExistingAgentEditor.DataRoot);
        studioAppearance.Changed += ApplyStudioAppearance;

        try
        {
            studioSystemColors = new UISettings();
            studioSystemColors.ColorValuesChanged += OnStudioWindowsColorsChanged;
        }
        catch (System.Runtime.InteropServices.COMException) { }
        try
        {
            studioAccessibility = new AccessibilitySettings();
            studioAccessibility.HighContrastChanged += OnStudioWindowsContrastChanged;
        }
        catch (System.Runtime.InteropServices.COMException) { }

        SyncThemeNames();
        RefreshWindowsAppearance();
        ApplyStudioAppearance(studioAppearance.Current);
        Closed += (_, _) => EndStudioAppearance();
    }

    private void EndStudioAppearance()
    {
        if (studioSystemColors is not null) studioSystemColors.ColorValuesChanged -= OnStudioWindowsColorsChanged;
        if (studioAccessibility is not null) studioAccessibility.HighContrastChanged -= OnStudioWindowsContrastChanged;
        if (studioAppearance is not null) studioAppearance.Changed -= ApplyStudioAppearance;
        studioSystemColors = null;
        studioAccessibility = null;
        studioAppearance = null;
        studioThemeDispatcher = null;
    }

    private void OnStudioWindowsColorsChanged(UISettings _, object args)
        => studioThemeDispatcher?.TryEnqueue(RefreshWindowsAppearance);

    private void OnStudioWindowsContrastChanged(AccessibilitySettings _, object args)
        => studioThemeDispatcher?.TryEnqueue(RefreshWindowsAppearance);

    private void RefreshWindowsAppearance()
    {
        if (studioAppearance is null) return;
        bool contrast = false;
        Windows.UI.Color? foreground = null;
        try { contrast = studioAccessibility?.HighContrast == true; }
        catch (System.Runtime.InteropServices.COMException) { }
        try { foreground = studioSystemColors?.GetColorValue(UIColorType.Foreground); }
        catch (System.Runtime.InteropServices.COMException) { }
        studioAppearance.SetWindowsAppearance(foreground is Windows.UI.Color color
            ? WindowsAppearance.FromForeground(color.R, color.G, color.B, contrast)
            : new WindowsAppearance(Application.Current.RequestedTheme == ApplicationTheme.Dark, contrast));
    }

    private void ApplyStudioAppearance(StudioResolvedTheme appearance)
    {
        bool contrast = appearance == StudioResolvedTheme.Contrast;
        bool dark = appearance == StudioResolvedTheme.Dark;
        Root.RequestedTheme = contrast ? ElementTheme.Default : dark ? ElementTheme.Dark : ElementTheme.Light;
        PrismImage.Visibility=contrast?Visibility.Collapsed:Visibility.Visible;
        GlassView.Visibility = contrast ? Visibility.Collapsed : Visibility.Visible;
        AtelierContrastPreview.Visibility = contrast ? Visibility.Visible : Visibility.Collapsed;
        UpdateStudioBackdrop();

        if (!AppWindowTitleBar.IsCustomizationSupported()) return;
        var bar = AppWindow.TitleBar;
        var ink = dark ? ColorHelper.FromArgb(255, 234, 243, 241) : ColorHelper.FromArgb(255, 26, 48, 51);
        var subdued = dark ? ColorHelper.FromArgb(255, 157, 184, 181) : ColorHelper.FromArgb(255, 70, 91, 91);
        var hover = dark ? ColorHelper.FromArgb(255, 45, 68, 70) : ColorHelper.FromArgb(255, 216, 233, 227);
        var pressed = dark ? ColorHelper.FromArgb(255, 58, 84, 84) : ColorHelper.FromArgb(255, 197, 221, 213);

        // A null override gives the system caption button its own contrast colors.
        bar.ButtonForegroundColor = contrast ? null : ink;
        bar.ButtonInactiveForegroundColor = contrast ? null : subdued;
        bar.ButtonBackgroundColor = contrast ? null : Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = contrast ? null : Colors.Transparent;
        bar.ButtonHoverForegroundColor = contrast ? null : ink;
        bar.ButtonPressedForegroundColor = contrast ? null : ink;
        bar.ButtonHoverBackgroundColor = contrast ? null : hover;
        bar.ButtonPressedBackgroundColor = contrast ? null : pressed;
    }

    private string? themeLanguage;
    private void SyncThemeNames()
    {
        if (studioAppearance is null || themeLanguage == ViewModel.Language) return;
        themeLanguage = ViewModel.Language;
        syncingStudioChoice = true;
        try
        {
            StudioThemePicker.ItemsSource = new[] {
                ViewModel["AppearanceLight"], ViewModel["AppearanceDark"], ViewModel["AppearanceSystem"]
            };
            StudioThemePicker.SelectedIndex = (int)studioAppearance.Choice;
        }
        finally { syncingStudioChoice = false; }
    }

    private void SetStudioPickerFromPreference()
    {
        if (studioAppearance is null) return;
        syncingStudioChoice = true;
        try { StudioThemePicker.SelectedIndex = (int)studioAppearance.Choice; }
        finally { syncingStudioChoice = false; }
    }

    private void OnStudioThemeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (syncingStudioChoice || studioAppearance is null || StudioThemePicker.SelectedIndex is < 0 or > 2) return;
        try { studioAppearance.Choose((StudioThemeChoice)StudioThemePicker.SelectedIndex); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SetStudioPickerFromPreference();
            ViewModel.ReportError(ViewModel["AppearanceSaveFailed"] + " " + error.Message);
        }
    }
}
