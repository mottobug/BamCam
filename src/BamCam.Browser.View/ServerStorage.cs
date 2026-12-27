using System.Net;
using System.Text.Json;

namespace BamCam.App;

public sealed record ServerFile(string Name, long Size, DateTime Modified);
public sealed record ServerFolder(IReadOnlyList<string> Folders, IReadOnlyList<ServerFile> Files);

/// <summary>The login has run out.</summary>
public sealed class LoginNeededException : Exception;

/// <summary>Somebody else changed the file since it was read.</summary>
public sealed class ServerConflictException : Exception;

/// <summary>
/// The files on the BamCam server the page came from (src/BamCam.Server). Every content has a tag: a file is written with
/// the tag of the content it was made from, so that the server notices when another computer has changed it meanwhile.
/// </summary>
public sealed class ServerStorage(HttpClient http)
{
    /// <summary>As tag: overwrite, whatever is there.</summary>
    public const string Anything = "*";

    private static string At(string call, string name, string value) => $"api/{call}?{name}={Uri.EscapeDataString(value)}";

    /// <summary>The content of a folder ("" is the top one); null when there is no such folder.</summary>
    public async Task<ServerFolder?> List(string folder)
    {
        using var response = await http.GetAsync(At("list", "folder", folder));
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await Check(response);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return new ServerFolder(
            json.RootElement.GetProperty("folders").EnumerateArray().Select(f => f.GetString()!).ToList(),
            json.RootElement.GetProperty("files").EnumerateArray()
                .Select(f => new ServerFile(f.GetProperty("name").GetString()!, f.GetProperty("size").GetInt64(), f.GetProperty("modified").GetDateTime())).ToList());
    }

    /// <summary>Null when there is no such file.</summary>
    public async Task<(byte[] Data, string Tag)?> Read(string path)
    {
        using var response = await http.GetAsync(At("file", "path", path));
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await Check(response);
        return (await response.Content.ReadAsByteArrayAsync(), TagOf(response));
    }

    /// <summary>
    /// Writes a file and returns its new tag. <paramref name="basis"/>: the tag of the content it was made from, null for a
    /// file that must not exist yet, or <see cref="Anything"/>.
    /// </summary>
    public async Task<string> Write(string path, byte[] data, string? basis)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, At("file", "path", path)) { Content = new ByteArrayContent(data) };
        if (basis == null) request.Headers.TryAddWithoutValidation("If-None-Match", "*");
        else request.Headers.TryAddWithoutValidation("If-Match", basis == Anything ? "*" : $"\"{basis}\"");
        using var response = await http.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.PreconditionFailed) throw new ServerConflictException();
        await Check(response);
        return TagOf(response);
    }

    /// <summary>False when the name is taken.</summary>
    public async Task<bool> CreateFolder(string path)
    {
        using var response = await http.PostAsync(At("folder", "path", path), null);
        if (response.StatusCode == HttpStatusCode.Conflict) return false;
        await Check(response);
        return true;
    }

    /// <summary>Null when the password was right, else what was wrong with it.</summary>
    public async Task<HttpStatusCode?> LogIn(string password)
    {
        using var response = await http.PostAsync("login", new FormUrlEncodedContent([new("password", password)]));
        return response.IsSuccessStatusCode ? null : response.StatusCode;
    }

    private static string TagOf(HttpResponseMessage response) =>
        response.Headers.ETag?.Tag.Trim('"') ?? throw new HttpRequestException("The answer has no tag.");

    private static async Task Check(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new LoginNeededException();
        if (response.IsSuccessStatusCode) return;
        var text = await response.Content.ReadAsStringAsync();
        throw new HttpRequestException(text.Length is > 0 and < 300 && !text.StartsWith('<') ? text : $"{(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode);
    }

    /// <summary>A name every system can store, as the server wants it (FileStore.ValidName).</summary>
    public static bool ValidName(string name) =>
        name.Length is > 0 and <= 200 && name[0] is not ('.' or ' ') && name[^1] is not ('.' or ' ') && !name.Any(c => char.IsControl(c) || "\\/:*?\"<>|".Contains(c));
}
