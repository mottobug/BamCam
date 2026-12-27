using System.Net;
using System.Text;
using BamCam.App;
using BamCam.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace BamCam.Tests;

/// <summary>The server for the browser version, asked over HTTP by the client the browser version uses.</summary>
public sealed class ServerTests : IAsyncLifetime
{
    private const string Password = "correct horse";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bamcam-server-" + Guid.NewGuid().ToString("N"));
    private readonly List<WebApplication> _apps = [];

    private string Data => Path.Combine(_dir, "data");
    private string Web => Path.Combine(_dir, "web");

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(Web, "_framework"));
        File.WriteAllText(Path.Combine(Web, "index.html"), "<html><head></head><body>page</body></html>");
        File.WriteAllText(Path.Combine(Web, "_framework", "a.wasm"), "plain");
        File.WriteAllText(Path.Combine(Web, "_framework", "a.wasm.br"), "packed");
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        foreach (var app in _apps) await app.DisposeAsync();
        Directory.Delete(_dir, recursive: true);
    }

    private async Task<HttpClient> Start(Login? login = null)
    {
        var app = ServerApp.Create(new ServerOptions(Data, Web, 0, login ?? Login.None));
        _apps.Add(app);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri($"http://127.0.0.1:{new Uri(address.Replace("[::]", "127.0.0.1")).Port}/") };
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public async Task Files_are_written_listed_and_read()
    {
        var server = new ServerStorage(await Start());
        Assert.True(await server.CreateFolder("Größe 5"));
        Assert.False(await server.CreateFolder("Größe 5"));
        var large = new byte[3_000_000];
        new Random(1).NextBytes(large);
        var tag = await server.Write("Größe 5/Plate & Co #1+2 %.cb", large, null);
        await server.Write("Größe 5/new/deep/a.nc", Bytes("G0"), null);

        Assert.Equal(["Größe 5"], (await server.List(""))!.Folders);
        var folder = (await server.List("Größe 5"))!;
        Assert.Equal(["new"], folder.Folders);
        var file = Assert.Single(folder.Files);
        Assert.Equal(("Plate & Co #1+2 %.cb", 3_000_000L), (file.Name, file.Size));
        Assert.InRange(DateTime.UtcNow - file.Modified.ToUniversalTime(), TimeSpan.FromMinutes(-1), TimeSpan.FromMinutes(1));

        var read = (await server.Read("Größe 5/Plate & Co #1+2 %.cb"))!.Value;
        Assert.Equal(large, read.Data);
        Assert.Equal(tag, read.Tag);
        // An ordinary file in an ordinary folder.
        Assert.Equal(large, File.ReadAllBytes(Path.Combine(Data, "Größe 5", "Plate & Co #1+2 %.cb")));
        Assert.Null(await server.List("nothing"));
        Assert.Null(await server.Read("nothing.cb"));
    }

    [Fact]
    public async Task A_change_of_somebody_else_is_not_overwritten()
    {
        var http = await Start();
        ServerStorage one = new(http), two = new(http);
        var first = await one.Write("a.cb", Bytes("1"), null);
        var second = await two.Write("a.cb", Bytes("2"), first);
        await Assert.ThrowsAsync<ServerConflictException>(() => one.Write("a.cb", Bytes("3"), first));
        await Assert.ThrowsAsync<ServerConflictException>(() => one.Write("a.cb", Bytes("3"), null));
        Assert.Equal("2", File.ReadAllText(Path.Combine(Data, "a.cb")));

        // Also not one that did not come through the server (Syncthing, a network share).
        File.WriteAllText(Path.Combine(Data, "a.cb"), "from outside");
        await Assert.ThrowsAsync<ServerConflictException>(() => two.Write("a.cb", Bytes("3"), second));
        // One that was deleted meanwhile is a change as well.
        File.Delete(Path.Combine(Data, "a.cb"));
        await Assert.ThrowsAsync<ServerConflictException>(() => two.Write("a.cb", Bytes("3"), second));

        await one.Write("a.cb", Bytes("3"), ServerStorage.Anything);
        Assert.Equal("3", File.ReadAllText(Path.Combine(Data, "a.cb")));
        // The same once more, as after an answer that got lost.
        await one.Write("a.cb", Bytes("3"), first);
    }

    [Fact]
    public async Task Of_two_at_the_same_time_only_one_writes()
    {
        var server = new ServerStorage(await Start());
        var tag = await server.Write("a.cb", Bytes("start"), null);
        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(async i =>
        {
            try
            {
                await server.Write("a.cb", Bytes("change " + i), tag);
                return 1;
            }
            catch (ServerConflictException) { return 0; }
        }));
        Assert.Equal(1, results.Sum());
    }

    [Fact]
    public async Task A_file_cannot_be_overwritten_without_saying_what_it_was_made_from()
    {
        var http = await Start();
        using var response = await http.PutAsync("api/file?path=a.cb", new StringContent("x"));
        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
        Assert.False(File.Exists(Path.Combine(Data, "a.cb")));
    }

    [Fact]
    public async Task Earlier_contents_are_kept()
    {
        var store = new FileStore(Data, versions: 3);
        for (var i = 0; i < 6; i++) await store.Write("Parts/a.cb", new MemoryStream(Bytes(i.ToString())), "*");
        var kept = Directory.GetFiles(Path.Combine(Data, ".bamcam", "versions", "Parts", "a.cb")).Order(StringComparer.Ordinal);
        Assert.Equal(["2", "3", "4"], kept.Select(File.ReadAllText));
        Assert.Empty(Directory.GetFiles(Path.Combine(Data, ".bamcam", "tmp")));
    }

    [Theory]
    [InlineData("../outside.cb")]
    [InlineData("a/../../outside.cb")]
    [InlineData("/etc/passwd")]
    [InlineData("C:/Windows/x.cb")]
    [InlineData("..\\outside.cb")]
    [InlineData("a//b.cb")]
    [InlineData(".bamcam/versions/a.cb")]
    [InlineData(".hidden")]
    [InlineData("NUL")]
    [InlineData("a/con.cb")]
    [InlineData("a.cb.")]
    [InlineData("a.cb::$DATA")]
    [InlineData("")]
    public async Task Nothing_outside_the_folder_can_be_reached(string path)
    {
        var server = new ServerStorage(await Start());
        Assert.Equal(HttpStatusCode.BadRequest, (await Assert.ThrowsAsync<HttpRequestException>(() => server.Write(path, [1], ServerStorage.Anything))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Assert.ThrowsAsync<HttpRequestException>(() => server.Read(path))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Assert.ThrowsAsync<HttpRequestException>(() => server.CreateFolder(path))).StatusCode);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Hidden_files_are_not_listed()
    {
        Directory.CreateDirectory(Path.Combine(Data, ".stfolder"));
        File.WriteAllText(Path.Combine(Data, ".secret"), "");
        File.WriteAllText(Path.Combine(Data, "a.cb"), "");
        var list = (await new ServerStorage(await Start()).List(""))!;
        Assert.Empty(list.Folders);
        Assert.Equal("a.cb", Assert.Single(list.Files).Name);
    }

    [Fact]
    public async Task Nothing_is_given_without_the_password()
    {
        var http = await Start(Login.FromPassword(Password));
        await Assert.ThrowsAsync<LoginNeededException>(() => new ServerStorage(http).List(""));
        await Assert.ThrowsAsync<LoginNeededException>(() => new ServerStorage(http).Write("a.cb", [1], null));
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync("_framework/a.wasm")).StatusCode);
        using var start = await http.GetAsync("");
        Assert.Equal((HttpStatusCode.Redirect, "login"), (start.StatusCode, start.Headers.Location!.ToString()));

        Assert.Equal(HttpStatusCode.Forbidden, await new ServerStorage(http).LogIn("wrong"));
        using var right = await LogIn(http, Password);
        Assert.Equal(HttpStatusCode.Redirect, right.StatusCode);
        var cookie = Assert.Single(right.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=strict", cookie);
        // The handler keeps the cookie, as a browser does.
        Assert.NotNull(await new ServerStorage(http).List(""));
        Assert.Contains("bamcam-server", await http.GetStringAsync(""));
    }

    private static Task<HttpResponseMessage> LogIn(HttpClient http, string password) =>
        http.PostAsync("login", new FormUrlEncodedContent([new("password", password)]));

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task Guessing_the_password_has_to_wait_and_a_login_runs_out()
    {
        var clock = new Clock();
        var login = Login.FromPassword(Password, clock);
        for (var i = 0; i < 5; i++) Assert.Equal((null, false), await login.Try("guess " + i));
        Assert.Equal((null, true), await login.Try(Password));
        clock.Now += TimeSpan.FromSeconds(11);
        var token = (await login.Try(Password)).Token;
        Assert.True(login.Valid(token));
        Assert.False(login.Valid(null));
        Assert.False(login.Valid(""));
        Assert.False(login.Valid(new string('0', 80)));
        Assert.False(login.Valid((token![0] == '0' ? "1" : "0") + token[1..]));
        Assert.False(Login.FromPassword(Password, clock).Valid(token)); // another server
        clock.Now += Login.Duration;
        Assert.False(login.Valid(token));
    }

    [Fact]
    public async Task The_password_is_stored_as_a_hash_and_logins_survive_a_restart()
    {
        Directory.CreateDirectory(_dir);
        var file = Path.Combine(_dir, "config", "login.json");
        Assert.False(Login.FromFile(file).Needed);
        var token = (await (await Login.FromOutside(Password, file)).Try(Password)).Token;
        Assert.DoesNotContain(Password, File.ReadAllText(file));
        Assert.True(Login.FromFile(file).Valid(token));
        Assert.True((await Login.FromOutside(Password, file)).Valid(token));
        // A new password ends every login.
        Assert.False((await Login.FromOutside("another password", file)).Valid(token));
    }

    [Theory]
    [InlineData("Sec-Fetch-Site", "cross-site")]
    [InlineData("Sec-Fetch-Site", "same-site")]
    [InlineData("Origin", "http://evil.example")]
    [InlineData("Host", "evil.example")]
    public async Task Other_pages_cannot_change_anything(string header, string value)
    {
        var http = await Start();
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/folder?path=x");
        request.Headers.TryAddWithoutValidation(header, value);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(request)).StatusCode);
        Assert.False(Directory.Exists(Path.Combine(Data, "x")));
    }

    [Fact]
    public async Task The_page_comes_packed_and_only_once()
    {
        var http = await Start();
        Assert.Equal("plain", await http.GetStringAsync("_framework/a.wasm"));
        using var request = new HttpRequestMessage(HttpMethod.Get, "_framework/a.wasm");
        request.Headers.TryAddWithoutValidation("Accept-Encoding", "gzip, deflate, br");
        using var response = await http.SendAsync(request);
        Assert.Equal("packed", await response.Content.ReadAsStringAsync());
        Assert.Equal(("application/wasm", "br"), (response.Content.Headers.ContentType!.MediaType, response.Content.Headers.ContentEncoding.Single()));

        using var again = new HttpRequestMessage(HttpMethod.Get, "_framework/a.wasm");
        again.Headers.TryAddWithoutValidation("Accept-Encoding", "br");
        again.Headers.IfNoneMatch.Add(response.Headers.ETag!);
        Assert.Equal(HttpStatusCode.NotModified, (await http.SendAsync(again)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("../data/a.cb")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("%2e%2e/data/a.cb")).StatusCode);
    }
}
