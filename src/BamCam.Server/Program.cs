using System.Text;
using BamCam.Server;

// BamCam-Server [password] [--data <folder>] [--web <folder>] [--port <number>] [--config <file>]
const string Usage = """
    BamCam-Server: BamCam in the browser, with the drawings in a folder of this computer.

      BamCam-Server                 starts the server (Ctrl+C stops it)
      BamCam-Server password        sets the password

      --data <folder>    the drawings (default: "data" beside the program)
      --web <folder>     the page, the content of BamCam-...-web.zip (default: "web" beside the program)
      --port <number>    default: 8080
      --config <file>    where the password is kept, as a hash

    Without a password the server answers only the computer it runs on.
    Each option can also be given as an environment variable: BAMCAM_SERVER_DATA, _WEB, _PORT, _CONFIG.
    BAMCAM_SERVER_PASSWORD_FILE names a file with the password (for containers).
    """;

var known = new[] { "data", "web", "port", "config" };
var given = new Dictionary<string, string>();
var setPassword = false;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "password") setPassword = true;
    else if (args[i].StartsWith("--") && known.Contains(args[i][2..]) && i + 1 < args.Length) given[args[i][2..]] = args[++i];
    else
    {
        Console.WriteLine(Usage);
        return args[i] is "--help" or "-h" ? 0 : 1;
    }
}

string Option(string name, string otherwise) =>
    given.GetValueOrDefault(name) ?? (Environment.GetEnvironmentVariable("BAMCAM_SERVER_" + name.ToUpperInvariant()) is { Length: > 0 } v ? v : otherwise);

var data = Option("data", Path.Combine(AppContext.BaseDirectory, "data"));
var web = Option("web", Path.Combine(AppContext.BaseDirectory, "web"));
// The folder is only made when the password is stored: a user without a home (docker --user) may not make one.
var config = Option("config", Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "BamCam-Server", "login.json"));

if (setPassword)
{
    var password = ReadPassword("New password: ");
    if (password.Length < 8)
    {
        Console.Error.WriteLine("At least 8 characters, please.");
        return 1;
    }
    if (!Console.IsInputRedirected && ReadPassword("Again: ") != password)
    {
        Console.Error.WriteLine("The two are not the same.");
        return 1;
    }
    try { Login.Save(password, config); }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"The password could not be stored: {e.Message}");
        return 1;
    }
    Console.WriteLine($"Password set ({config}). Restart the server if it is running.");
    return 0;
}

if (!int.TryParse(Option("port", "8080"), out var port) || port is < 1 or > 65535)
{
    Console.Error.WriteLine("The port must be a number from 1 to 65535.");
    return 1;
}
if (!File.Exists(Path.Combine(web, "index.html")))
{
    Console.Error.WriteLine($"There is no page in {Path.GetFullPath(web)}. Unpack BamCam-...-web.zip there, or name the folder with --web.");
    return 1;
}

Login login;
try
{
    login = Environment.GetEnvironmentVariable("BAMCAM_SERVER_PASSWORD_FILE") is { Length: > 0 } secret
        ? await Login.FromOutside(File.ReadAllText(secret).TrimEnd('\r', '\n') is { Length: >= 8 } p ? p : throw new InvalidDataException("The password needs at least 8 characters."), config)
        : Login.FromFile(config);
}
catch (Exception e)
{
    // Never on without a password because it could not be read.
    Console.Error.WriteLine($"The password could not be read: {e.Message}");
    return 1;
}

// In a container "this computer" is the container itself: without a password nobody could reach the server.
if (!login.Needed && Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") == "true")
{
    Console.Error.WriteLine("No password set. In a container the server needs one: docker compose run --rm bamcam password");
    return 1;
}
try { FileStore.CheckWritable(data); }
catch (Exception e) when (e is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"The folder for the drawings cannot be written: {e.Message}");
    return 1;
}

await using var app = ServerApp.Create(new ServerOptions(data, web, port, login));
try { await app.StartAsync(); }
catch (IOException e)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
Console.WriteLine($"BamCam:   http://localhost:{port}");
Console.WriteLine($"Drawings: {Path.GetFullPath(data)}");
Console.WriteLine(login.Needed
    ? "Other computers can reach it by the name of this one. The connection is not encrypted: use it only in your own network, or behind a web server with HTTPS."
    : "No password set: only this computer can reach it. Set one with: BamCam-Server password");
await app.WaitForShutdownAsync();
return 0;

static string ReadPassword(string question)
{
    if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
    Console.Write(question);
    var text = new StringBuilder();
    while (Console.ReadKey(intercept: true) is { Key: not ConsoleKey.Enter } key)
    {
        if (key.Key == ConsoleKey.Backspace)
        {
            if (text.Length > 0) text.Length--;
        }
        else if (!char.IsControl(key.KeyChar)) text.Append(key.KeyChar);
    }
    Console.WriteLine();
    return text.ToString();
}
