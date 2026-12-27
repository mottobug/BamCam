using System.Net;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Net.Http.Headers;

namespace BamCam.Server;

/// <param name="Data">The folder with the drawings.</param>
/// <param name="Web">The folder with the page (the content of BamCam-…-web.zip).</param>
/// <param name="Port">0: any free one.</param>
public sealed record ServerOptions(string Data, string Web, int Port, Login Login);

/// <summary>
/// The page, the login and the files:
/// <code>
/// GET  api/list?folder=   folders and files
/// GET  api/file?path=     a file, its tag as ETag
/// PUT  api/file?path=     writes it; If-Match: the tag it was made from, or * ; If-None-Match: * for a new file
/// POST api/folder?path=   a new folder
/// </code>
/// </summary>
public static class ServerApp
{
    private const long LargestFile = 512L << 20;

    public static WebApplication Create(ServerOptions options)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = 64 << 10;
            // Without a password nobody but this computer.
            if (options.Login.Needed) kestrel.ListenAnyIP(options.Port);
            else if (options.Port != 0) kestrel.ListenLocalhost(options.Port);
            else kestrel.Listen(IPAddress.Loopback, 0);
        });
        var app = builder.Build();
        var store = new FileStore(options.Data);
        app.Use((context, next) => Guard(context, next, options.Login));
        app.MapGet("/login", (HttpContext context) => LoginPage(context, options.Login, null));
        app.MapPost("/login", (Delegate)((HttpContext context) => LogIn(context, options.Login)));
        app.MapPost("/logout", (HttpContext context) =>
        {
            context.Response.Cookies.Delete(Login.Cookie);
            return Results.Redirect("login");
        });
        MapFiles(app, store);
        app.MapFallback("{**path}", Page(options.Web));
        return app;
    }

    private static async Task Guard(HttpContext context, RequestDelegate next, Login login)
    {
        var (request, response) = (context.Request, context.Response);
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers.XFrameOptions = "DENY";
        response.Headers["Referrer-Policy"] = "same-origin";

        // Without a password: another page could point its own name at this computer and read the answers.
        if (!login.Needed && request.Host.Host is not ("localhost" or "127.0.0.1" or "[::1]"))
        {
            response.StatusCode = StatusCodes.Status403Forbidden;
            await response.WriteAsync("BamCam has no password yet and answers only at http://localhost.");
            return;
        }
        // Changes only from the page itself, not from another one in the same browser.
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method) && !FromOwnPage(request))
        {
            response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        if (request.Path != "/login" && !login.Valid(request.Cookies[Login.Cookie]))
        {
            if (request.Path.StartsWithSegments("/api")) response.StatusCode = StatusCodes.Status401Unauthorized;
            else if (request.Path == "/") response.Redirect("login");
            else response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        try { await next(context); }
        catch (BadPathException e) when (!response.HasStarted)
        {
            response.StatusCode = StatusCodes.Status400BadRequest;
            await response.WriteAsync(e.Message);
        }
    }

    /// <summary>What the browser says about the origin. Programs that are no browsers say nothing: they send no foreign cookie either.</summary>
    private static bool FromOwnPage(HttpRequest request)
    {
        var site = request.Headers["Sec-Fetch-Site"].ToString();
        if (site.Length > 0) return site is "same-origin" or "none";
        var origin = request.Headers.Origin.ToString();
        return origin.Length == 0 || Uri.TryCreate(origin, UriKind.Absolute, out var from) && from.Authority.Equals(request.Host.Value, StringComparison.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------------ files

    private static void MapFiles(WebApplication app, FileStore store)
    {
        app.MapGet("/api/list", (string? folder) => store.List(folder) is { } listing ? Results.Ok(listing) : Results.NotFound());

        app.MapGet("/api/file", async (string path, HttpContext context) =>
        {
            if (await store.Read(path, context.RequestAborted) is not { } file) return Results.NotFound();
            context.Response.Headers.CacheControl = "no-store";
            // Never as a page: a stored file must not run in the browser as part of BamCam.
            context.Response.Headers.ContentDisposition = "attachment";
            return Results.File(file.Data, "application/octet-stream", entityTag: new EntityTagHeaderValue($"\"{file.Tag}\""));
        });

        app.MapPut("/api/file", async (string path, HttpContext context) =>
        {
            var request = context.Request;
            var match = request.Headers.IfMatch.ToString().Trim('"');
            // Without saying what the file was made from, a change of somebody else would be lost unnoticed.
            if (match.Length == 0 && request.Headers.IfNoneMatch != "*") return Results.StatusCode(StatusCodes.Status428PreconditionRequired);
            var (result, tag) = await store.Write(path, request.Body, match.Length == 0 ? null : match, context.RequestAborted);
            if (tag.Length > 0) context.Response.Headers.ETag = $"\"{tag}\"";
            return Results.StatusCode(result == WriteResult.Conflict ? StatusCodes.Status412PreconditionFailed : StatusCodes.Status204NoContent);
        }).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(LargestFile));

        app.MapPost("/api/folder", (string path) => Results.StatusCode(store.CreateFolder(path) ? StatusCodes.Status201Created : StatusCodes.Status409Conflict));
        app.Map("/api/{**rest}", () => Results.NotFound());
    }

    // ------------------------------------------------------------------ login

    private static async Task<IResult> LogIn(HttpContext context, Login login)
    {
        if (!context.Request.HasFormContentType) return Results.BadRequest();
        var password = (await context.Request.ReadFormAsync())["password"].ToString();
        var (token, wait) = await login.Try(password);
        if (token == null) return LoginPage(context, login, wait);
        context.Response.Cookies.Append(Login.Cookie, token, new CookieOptions
        {
            HttpOnly = true, SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Strict, MaxAge = Login.Duration,
            // Behind another web server the connection to the browser may be encrypted although this one is not.
            Secure = context.Request.IsHttps || context.Request.Headers["X-Forwarded-Proto"] == "https",
        });
        return Results.Redirect("./");
    }

    /// <param name="wait">Null: not tried yet; false: wrong password; true: too many wrong ones.</param>
    private static IResult LoginPage(HttpContext context, Login login, bool? wait)
    {
        if (!login.Needed) return Results.Redirect("./");
        var german = context.Request.Headers.AcceptLanguage.ToString().StartsWith("de", StringComparison.OrdinalIgnoreCase);
        var french = context.Request.Headers.AcceptLanguage.ToString().StartsWith("fr", StringComparison.OrdinalIgnoreCase);
        string L(string en, string de, string fr) => german ? de : french ? fr : en;
        var note = wait switch
        {
            null => "",
            false => L("Wrong password.", "Falsches Passwort.", "Mot de passe incorrect."),
            true => L("Too many wrong passwords. Wait a moment.", "Zu viele falsche Passwörter. Bitte kurz warten.", "Trop de mots de passe incorrects. Patientez un instant."),
        };
        context.Response.Headers.CacheControl = "no-store";
        var html = $$"""
            <!DOCTYPE html>
            <html lang="{{L("en", "de", "fr")}}">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <title>BamCam</title>
              <style>
                body { font: 16px sans-serif; display: grid; place-content: center; min-height: 100vh; margin: 0; background: #f0f0f0; color: #222; }
                form { display: grid; gap: 12px; width: 280px; padding: 24px; background: #fff; border: 1px solid #bbb; }
                h1 { font-size: 22px; margin: 0; } p { margin: 0; color: #b00020; } input, button { font: inherit; padding: 8px; }
              </style>
            </head>
            <body>
              <form method="post" action="login">
                <h1>BamCam</h1>
                <label for="password">{{L("Password", "Passwort", "Mot de passe")}}</label>
                <input id="password" name="password" type="password" autocomplete="current-password" required autofocus>
                <p role="alert">{{note}}</p>
                <button>{{L("Log in", "Anmelden", "Se connecter")}}</button>
              </form>
            </body>
            </html>
            """;
        return Results.Content(html, "text/html; charset=utf-8", statusCode: wait switch
        {
            null => 200, false => StatusCodes.Status403Forbidden, true => StatusCodes.Status429TooManyRequests,
        });
    }

    // ------------------------------------------------------------------ the page

    private static RequestDelegate Page(string web)
    {
        var files = new PhysicalFileProvider(Path.GetFullPath(web));
        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".dat"] = types.Mappings[".blat"] = types.Mappings[".pdb"] = "application/octet-stream";
        return async context =>
        {
            var (request, response) = (context.Request, context.Response);
            if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
            {
                response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                return;
            }
            // Asked for each time, and answered with "not changed": after an update nobody runs a mixture of old and new files.
            response.Headers.CacheControl = "no-cache";
            var path = request.Path == "/" ? "/index.html" : request.Path.Value!;
            var file = files.GetFileInfo(path);
            if (!file.Exists || file.IsDirectory)
            {
                response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            if (path == "/index.html")
            {
                // The page learns from this that it can keep its files here.
                using var reader = new StreamReader(file.CreateReadStream());
                var html = (await reader.ReadToEndAsync()).Replace("</head>", "  <meta name=\"bamcam-server\" content=\"1\">\n</head>");
                await Results.Content(html, "text/html; charset=utf-8").ExecuteAsync(context);
                return;
            }
            var type = types.TryGetContentType(path, out var known) ? known : "application/octet-stream";
            var encodings = request.Headers.AcceptEncoding.ToString().Split(',').Select(e => e.Split(';')[0].Trim()).ToHashSet();
            foreach (var (encoding, ending) in new[] { ("br", ".br"), ("gzip", ".gz") })
            {
                var packed = files.GetFileInfo(path + ending);
                if (!packed.Exists || packed.LastModified < file.LastModified.AddMinutes(-1)) continue;
                response.Headers.Vary = "Accept-Encoding";
                if (!encodings.Contains(encoding)) continue;
                response.Headers.ContentEncoding = encoding;
                file = packed;
                break;
            }
            var tag = new EntityTagHeaderValue($"\"{file.LastModified.UtcTicks:x}-{file.Length:x}\"");
            await Results.File(file.PhysicalPath!, type, lastModified: file.LastModified, entityTag: tag).ExecuteAsync(context);
        };
    }
}
