using System.Windows;

namespace WattSpent;

public partial class App : Application
{
    // The dashboard redraws once per second and needs no GPU-backed rendering surface.
    public App() => System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
}

