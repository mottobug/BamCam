using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using BamCam.App.Services;
using BamCam.App.Services.Mcp;
using BamCam.Core.Post;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

/// <summary>AI assistants working with the open drawing (Tools ▸ Options ▸ Allow AI Assistants).</summary>
public partial class MainWindow
{
    private McpServer? _mcp;
    private McpTools? _mcpTools;

    private void InitAiAssistants()
    {
        AiText.PointerPressed += (_, _) => _ = AskAboutConnections();
        Closed += (_, _) => _mcp?.Dispose();
        // Only when plugins and the drawing given at start are there.
        Opened += async (_, _) =>
        {
            await _pluginsReady.Task;
            ApplyAiAssistants();
        };
    }

    /// <summary>Switches the connection on or off as the options say.</summary>
    private void ApplyAiAssistants()
    {
        if (_settings.AllowAiAssistants == (_mcp != null) || _screenshotMode) return;
        if (_mcp != null)
        {
            _mcp.Dispose();
            _mcp = null;
            ShowConnections();
            Log(T("AI assistants: connection switched off."));
            return;
        }
        _mcpTools ??= new McpTools(new McpHost(this));
        var tools = _mcpTools;
        _mcp = new McpServer((connection, tool, arguments) => Dispatcher.UIThread.InvokeAsync(() => CallTool(tools, connection, tool, arguments)));
        _mcp.ConnectionsChanged += () => Dispatcher.UIThread.Post(ShowConnections);
        _mcp.Start();
        ShowConnections();
        Log(F("AI assistants: BamCam waits for a connection. Enter this command as an MCP server in the assistant: {0}", $"\"{ProgramPath}\" {McpBridge.Option}"));
    }

    /// <summary>The program as it is started from outside (an AppImage: its file, not the place where it is unpacked).</summary>
    private static string ProgramPath => Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } image ? image : Environment.ProcessPath ?? "BamCam";

    private async Task<JsonObject> CallTool(McpTools tools, McpConnection connection, string tool, JsonObject arguments)
    {
        try
        {
            return await tools.Call(connection, tool, arguments);
        }
        catch (Exception ex)
        {
            ReportError(ex);
            return McpProtocol.Failure("Internal error in BamCam: " + ex.Message);
        }
        finally
        {
            ShowConnections();
        }
    }

    private static string ClientName(McpConnection connection) => connection.Client.Length > 0 ? connection.Client : T("unknown assistant");

    private void ShowConnections()
    {
        var connections = _mcp?.Connections() ?? [];
        AiText.IsVisible = _mcp != null;
        AiText.Text = connections.Count == 0 ? T("AI: waiting")
            : F("AI: {0}", string.Join(", ", connections.Select(c => c.MayChange == true ? F("{0} (may change)", ClientName(c)) : F("{0} (reads)", ClientName(c)))));
    }

    /// <summary>A click on the AI field: what the connected assistants may do.</summary>
    private async Task AskAboutConnections()
    {
        if (_mcp is not { } server) return;
        var connections = server.Connections();
        if (connections.Count == 0)
        {
            await Dialogs.Message(this, T("AI Assistants"), F("No AI assistant is connected. Enter this command as an MCP server in the assistant:\n\n{0}", $"\"{ProgramPath}\" {McpBridge.Option}"));
            return;
        }
        var answer = await Dialogs.Choose(this, T("AI Assistants"), F("Connected: {0}", string.Join(", ", connections.Select(ClientName))),
            T("May change"), T("Only read"), T("Switch off"), T("Cancel"));
        if (answer is 0 or 1)
            foreach (var c in connections) c.MayChange = answer == 0;
        if (answer == 2)
        {
            _settings.AllowAiAssistants = false;
            SaveSettings();
            ApplyAiAssistants();
        }
        ShowConnections();
    }

    private sealed class McpHost(MainWindow window) : IMcpHost
    {
        public DocumentSession Session => window._session;

        public string? BusyReason =>
            window._generating ? "BamCam is generating toolpaths. Try again in a moment."
            : window.OwnedWindows.Any(w => w.IsDialog) ? "A dialog is open in BamCam. Ask the user to close it."
            : window.View.Tool is Sketching.SketchTool ? "The user is editing a sketch. Ask them to finish it."
            : window._pickingOp != null ? "The user is choosing the objects of an operation. Ask them to finish it."
            : null;

        public async Task<bool> AskMayChange(string client)
        {
            window.Activate();
            var name = client.Length > 0 ? client : T("unknown assistant");
            var allowed = await Dialogs.Ask(window, T("AI Assistants"),
                F("The AI assistant \"{0}\" wants to change the drawing.\n\nAllow it as long as it is connected? Each change can be undone. Check toolpaths and G-code before you run them on the machine.", name), withCancel: false) == true;
            // The question counts as open until the window has let go of it.
            for (var i = 0; i < 50 && window.OwnedWindows.Any(w => w.IsDialog); i++) await Task.Delay(20);
            window.Log(allowed ? F("AI assistant \"{0}\" may change the drawing.", name) : F("AI assistant \"{0}\" may only read.", name));
            return allowed;
        }

        public Task<bool> Generate(PostScope scope) => window.GenerateToolpathsAsync(scope);
        public PostResult Post(PostScope scope) => window.PostDrawing(scope).Result;
        public string PostProcessor => window._system.Resolve(Session.Document.Machining.PostProcessor).Name;
        public byte[] Picture(string view) => window.ViewPicture(view);
        public string Messages => window.Messages.Text ?? "";
        public void Log(string message) => window.Log(message);
    }

    /// <summary>The drawing area as PNG, seen from a direction or as it is; the view on the screen stays.</summary>
    private byte[] ViewPicture(string plane)
    {
        var view = View.View;
        var (yaw, pitch, scale, pan) = (view.Yaw, view.Pitch, view.Scale, view.Pan);
        try
        {
            if (plane != "current") View.SetStandardView(plane);
            using var picture = new RenderTargetBitmap(new PixelSize(Math.Max(1, (int)View.Bounds.Width), Math.Max(1, (int)View.Bounds.Height)));
            picture.Render(View);
            using var stream = new MemoryStream();
            picture.Save(stream);
            return stream.ToArray();
        }
        finally
        {
            view.SetRotation(yaw, pitch);
            (view.Scale, view.Pan) = (scale, pan);
            View.Invalidate();
        }
    }
}
