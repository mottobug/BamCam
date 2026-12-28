using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using BamCam.Core.Cam;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

/// <summary>A CAM style in a window of its own (double click in the System tab), e.g. beside another one.</summary>
public sealed class StyleEditorWindow : Window
{
    public StyleEditorPanel Editor { get; }

    public StyleEditorWindow(CamStyleLibrary library, CamStyle style, bool readOnly, StyleEditorHost host, MachineOp? showFor = null)
    {
        Width = 520;
        Height = 700;
        MinWidth = 380;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Editor = new StyleEditorPanel(library, style, readOnly, host, showFor);
        UpdateTitle();

        var close = new Button { Content = T("Close"), IsCancel = true, MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10) };
        close.Click += (_, _) => Close();
        var root = new DockPanel();
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(close);
        root.Children.Add(Editor);
        Content = root;
        Closing += (_, _) => Editor.CommitName();
    }

    public void UpdateTitle() => Title = F("CAM Style: {0} ({1})", Editor.Style, Editor.Library.Name);

    public void Reload()
    {
        Editor.Reload();
        UpdateTitle();
    }
}
