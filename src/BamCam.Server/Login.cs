using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BamCam.Server;

/// <summary>
/// One password for all. Stored is only its hash (PBKDF2). A login is a signed cookie, so it survives a restart of the
/// server; its key depends on the password: with a new one everybody has to log in again.
/// </summary>
public sealed class Login
{
    public const string Cookie = "bamcam";
    public static readonly TimeSpan Duration = TimeSpan.FromDays(30);
    private const int Iterations = 600_000;

    private sealed record Stored(string Salt, string Hash, string Secret);

    private readonly byte[]? _salt, _hash, _key;
    private readonly SemaphoreSlim _checking = new(1, 1);
    private readonly TimeProvider _time;
    private int _failures;
    private DateTimeOffset _blockedUntil;

    private Login(Stored? stored, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        if (stored == null) return;
        (_salt, _hash) = (Convert.FromBase64String(stored.Salt), Convert.FromBase64String(stored.Hash));
        _key = HMACSHA256.HashData(Convert.FromBase64String(stored.Secret), _hash);
    }

    /// <summary>Without a password there is no login, and the server answers only the computer it runs on.</summary>
    public bool Needed => _hash != null;

    public static Login None { get; } = new(null);

    public static Login FromPassword(string password, TimeProvider? time = null) => new(Make(password), time);

    /// <summary>
    /// A password given from outside (a container). Kept as a hash in the file as well when that can be written: the logins
    /// stay valid when the server starts again with the same password.
    /// </summary>
    public static async Task<Login> FromOutside(string password, string file)
    {
        try
        {
            if (File.Exists(file) && FromFile(file) is var before && (await before.Try(password)).Token != null) return before;
            Save(password, file);
            return FromFile(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return FromPassword(password);
        }
    }

    /// <summary>The password set with "BamCam-Server password", if any.</summary>
    public static Login FromFile(string file) =>
        File.Exists(file) ? new(JsonSerializer.Deserialize<Stored>(File.ReadAllText(file)) ?? throw new InvalidDataException($"{file} is empty.")) : None;

    public static void Save(string password, string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var temp = file + ".tmp";
        File.Delete(temp);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var stream = new FileStream(temp, options)) JsonSerializer.Serialize(stream, Make(password));
        File.Move(temp, file, overwrite: true);
    }

    private static Stored Make(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        return new(Convert.ToBase64String(salt), Convert.ToBase64String(Hash(password, salt)), Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
    }

    private static byte[] Hash(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, 32);

    /// <summary>
    /// The cookie for the right password, else null. After five wrong ones the next has to wait, for all: behind another
    /// web server every visitor has the same address. One is checked at a time, as each costs computing time.
    /// </summary>
    public async Task<(string? Token, bool Wait)> Try(string password)
    {
        if (_hash == null || password.Length > 1000) return (null, false);
        await _checking.WaitAsync();
        try
        {
            if (_time.GetUtcNow() < _blockedUntil) return (null, true);
            var right = CryptographicOperations.FixedTimeEquals(await Task.Run(() => Hash(password, _salt!)), _hash);
            _failures = right ? 0 : _failures + 1;
            if (_failures >= 5) _blockedUntil = _time.GetUtcNow() + TimeSpan.FromSeconds(Math.Min(300, 10 << Math.Min(_failures - 5, 5)));
            return (right ? Token(_time.GetUtcNow() + Duration) : null, false);
        }
        finally { _checking.Release(); }
    }

    private string Token(DateTimeOffset until)
    {
        var data = new byte[8 + 32];
        BinaryPrimitives.WriteInt64BigEndian(data, until.ToUnixTimeSeconds());
        HMACSHA256.HashData(_key!, data.AsSpan(0, 8), data.AsSpan(8));
        return Convert.ToHexStringLower(data);
    }

    public bool Valid(string? token)
    {
        if (_key == null) return true;
        if (token is not { Length: 80 } || !token.All(char.IsAsciiHexDigit)) return false;
        var data = Convert.FromHexString(token);
        return CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(_key, data.AsSpan(0, 8)), data.AsSpan(8))
            && BinaryPrimitives.ReadInt64BigEndian(data) > _time.GetUtcNow().ToUnixTimeSeconds();
    }
}
