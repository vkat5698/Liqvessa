using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;

namespace Liqvessa.Studio.Controls;

public sealed partial class LiquidGlassView
{
    internal (bool active,bool keyboardFocusable) SelectAtelierForWindowCheck(bool regular)
    {
        var chosen=regular?AtelierRegular:AtelierClear;
        var peer=new Microsoft.UI.Xaml.Automation.Peers.ToggleButtonAutomationPeer(chosen);
        var toggle=(Microsoft.UI.Xaml.Automation.Provider.IToggleProvider)peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Toggle);
        if (chosen.IsChecked!=true) toggle.Toggle();
        bool active=atelierRegular==regular && (AtelierRegular.IsChecked==true)==regular && (AtelierClear.IsChecked==true)!=regular;
        bool focuses=chosen.Focus(FocusState.Keyboard)&&ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(chosen.XamlRoot),chosen);
        return (active,focuses&&chosen.IsTabStop&&chosen.UseSystemFocusVisuals);
    }

    internal CanvasRenderTarget RenderAtelierStageForWindowCheck(CanvasDevice device,bool regular)
    {
        var width=(float)ActualWidth;var height=(float)ActualHeight;
        using var scene=CreateAtelierScene(device,width,height);
        var target=new CanvasRenderTarget(device,width,height,96);
        using(var d=target.CreateDrawingSession()) RenderAtelier(d,scene,width,height,settings,regular,true);
        return target;
    }
}
