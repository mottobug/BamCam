using System.Diagnostics;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Security.Cryptography;
using BamCam.Core.Cam;
using BamCam.Core.Localization;
using BamCam.Core.Model;
using BamCam.Core.Post;
using BamCam.Plugins;

namespace BamCam.App.Services;

public enum PluginState { NotApproved, Disabled, Loaded, Failed, Duplicate }

/// <summary>A plugin assembly found in a plugin folder.</summary>
public sealed class PluginInfo
{
    public required string Path { get; init; }
    public required string Name { get; init; }
    public required string Vendor { get; init; }
    public required string Version { get; init; }
    /// <summary>SHA-256 of the file: an approval is only valid for exactly this file.</summary>
    public required string Hash { get; init; }
    public PluginState State { get; set; } = PluginState.NotApproved;
    public string? Error { get; set; }
    /// <summary>The file used instead of this one when the same plugin is installed twice.</summary>
    public string? DuplicateOf { get; set; }
    /// <summary>Exactly the file that came with this BamCam: it runs without asking, unless switched off.</summary>
    public bool Bundled { get; set; }
#if BROWSER
    /// <summary>The plugin is part of the program (the browser version): its class.</summary>
    public Type? BuiltIn { get; init; }
#endif
}

/// <summary>Approval of a plugin file, stored in the settings.</summary>
public sealed class PluginApproval
{
    public string File { get; set; } = "";
    public string Hash { get; set; } = "";
    public bool Enabled { get; set; }
}

/// <summary>A command registered by a plugin.</summary>
public sealed record PluginCommandEntry(PluginInfo Plugin, PluginCommand Command);

/// <summary>A machining operation type registered by a plugin.</summary>
public sealed record PluginOperationEntry(PluginInfo Plugin, string XmlName, string DisplayType, Func<MachineOp> Create, string? Icon = null);

/// <summary>A file format added by a plugin (importer or exporter).</summary>
public sealed record PluginFileFormatEntry(PluginInfo Plugin, FileFormat Format, Func<string, CadDocument>? Read, Action<CadDocument, string>? Write)
{
    public bool Handles(string path) => Format.Extensions.Any(x =>
        string.Equals("." + x.TrimStart('.'), System.IO.Path.GetExtension(path), StringComparison.OrdinalIgnoreCase));

    /// <summary>File dialog patterns ("*.xyz").</summary>
    public List<string> Patterns => Format.Extensions.Select(x => "*." + x.TrimStart('.')).ToList();
}

/// <summary>
/// Finds, approves and loads plugins (.NET assemblies referencing BamCam.PluginApi) from the plugin folders.
/// Discovery only reads metadata; code runs only after the user approved the exact file.
/// </summary>
public sealed class PluginManager
{
    public const string ApiAssembly = "BamCam.PluginApi";

    public List<PluginInfo> Plugins { get; } = [];
    public List<PluginCommandEntry> Commands { get; } = [];

    /// <summary>
    /// The toolbar buttons of plugin commands, in order: a command with an icon gets its own button; the commands of one
    /// plugin with the same <see cref="PluginCommand.ToolbarGroup"/> share one button (a menu), when one of them has an icon.
    /// </summary>
    public static List<List<PluginCommandEntry>> ToolbarButtons(IEnumerable<PluginCommandEntry> commands)
    {
        var all = commands.ToList();
        var buttons = new List<List<PluginCommandEntry>>();
        var groups = new HashSet<(PluginInfo, string)>();
        foreach (var entry in all)
        {
            if (string.IsNullOrWhiteSpace(entry.Command.ToolbarGroup))
            {
                if (!string.IsNullOrWhiteSpace(entry.Command.Icon)) buttons.Add([entry]);
                continue;
            }
            var key = (entry.Plugin, entry.Command.ToolbarGroup);
            if (!groups.Add(key)) continue;
            var members = all.Where(c => c.Plugin == entry.Plugin && c.Command.ToolbarGroup == key.Item2).ToList();
            if (members.Any(c => !string.IsNullOrWhiteSpace(c.Command.Icon))) buttons.Add(members);
        }
        return buttons;
    }
    public List<PluginOperationEntry> Operations { get; } = [];
    public List<PluginFileFormatEntry> Importers { get; } = [];
    public List<PluginFileFormatEntry> Exporters { get; } = [];

    /// <summary>Editors of plugin object types (by type), opened by a double-click on such an object.</summary>
    public Dictionary<Type, Func<ICommandContext, ParametricEntity, Task>> EntityEditors { get; } = [];

    /// <summary>The plugin folder in the user's system folder.</summary>
    public static string UserFolder => System.IO.Path.Combine(SystemLibrary.SystemFolder, "plugins");

    /// <summary>Folders searched for plugins: next to the program (bundled) and in the system folder.</summary>
    /// <summary>
    /// The language folders of the loaded plugins: a <c>lang</c> folder next to a plugin's DLL with files such as
    /// <c>de.json</c> (in the format of BamCam's own language files, the English text as the key). BamCam reads them
    /// for the texts it shows of a plugin: the names and help of its machining operations and their parameters.
    /// </summary>
    public IReadOnlyList<string> LanguageFolders() =>
        Plugins.Where(p => p.State == PluginState.Loaded)
            .Select(p => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(p.Path) ?? "", "lang"))
            .Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static IEnumerable<string> Folders => [System.IO.Path.Combine(AppContext.BaseDirectory, "plugins"), UserFolder];

    /// <summary>
    /// SHA-256 of the plugins that came with this BamCam, compiled into the program by build/package.ps1. It is not a file
    /// beside the plugins, because the program folder can be writable: a changed plugin is asked about like any other.
    /// </summary>
    public static IReadOnlySet<string> BundledHashes { get; } = typeof(PluginManager).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Where(a => a.Key == "BundledPluginHashes")
        .SelectMany(a => (a.Value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Lists plugin assemblies (without running them) and applies the stored approvals.</summary>
    /// <param name="bundled">Hashes of the plugins that need no approval; by default <see cref="BundledHashes"/>.</param>
    public void Discover(IEnumerable<string> folders, IReadOnlyList<PluginApproval> approvals, IReadOnlySet<string>? bundled = null)
    {
        bundled ??= BundledHashes;
        Plugins.Clear();
#if BROWSER
        Plugins.AddRange(BuiltInPlugins.All());
#endif
        foreach (var folder in folders.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
        foreach (var file in Directory.GetFiles(folder, "*.dll", SearchOption.AllDirectories).Order())
        {
            if (Inspect(file) is not { } info) continue;
            info.Bundled = bundled.Contains(info.Hash);
            var approval = approvals.FirstOrDefault(a => string.Equals(a.File, info.Path, StringComparison.OrdinalIgnoreCase));
            // Approved files stay "Disabled" until they are loaded.
            info.State = !info.Bundled && (approval == null || approval.Hash != info.Hash) ? PluginState.NotApproved : PluginState.Disabled;
            Plugins.Add(info);
        }
        MarkDuplicates();
    }

    /// <summary>
    /// The same plugin in several places would register everything twice. The last one found is used, so that the
    /// user's own folder wins over the folder next to the program; the others are neither asked about nor loaded.
    /// </summary>
    private void MarkDuplicates()
    {
        var same = Plugins.GroupBy(p => (File: System.IO.Path.GetFileName(p.Path).ToUpperInvariant(), p.Name, p.Vendor));
        foreach (var group in same)
        {
            var used = group.Last();
            foreach (var other in group.Where(p => p != used))
            {
                other.State = PluginState.Duplicate;
                other.DuplicateOf = used.Path;
            }
        }
    }

    /// <summary>
    /// True when the stored approval enables exactly this file. A plugin that came with BamCam is on unless the user
    /// switched it off, also after an update changed the file.
    /// </summary>
    public static bool IsEnabled(PluginInfo p, IReadOnlyList<PluginApproval> approvals)
    {
        if (p.State == PluginState.Duplicate) return false;
        var approval = approvals.FirstOrDefault(a => string.Equals(a.File, p.Path, StringComparison.OrdinalIgnoreCase));
        return p.Bundled ? approval is not { Enabled: false } : approval is { Enabled: true } && approval.Hash == p.Hash;
    }

    /// <summary>
    /// Plugin information from the file's metadata, or null when it is no plugin (does not reference the plugin API).
    /// Nothing of the file is executed.
    /// </summary>
    public static PluginInfo? Inspect(string file)
    {
        try
        {
            using (var stream = File.OpenRead(file))
            using (var pe = new PEReader(stream))
            {
                if (!pe.HasMetadata) return null;
                var md = pe.GetMetadataReader();
                if (!md.IsAssembly) return null;
                if (md.GetString(md.GetAssemblyDefinition().Name) == ApiAssembly) return null;
                var referencesApi = md.AssemblyReferences.Any(h => md.GetString(md.GetAssemblyReference(h).Name) == ApiAssembly);
                if (!referencesApi) return null;
            }
            var version = FileVersionInfo.GetVersionInfo(file);
            var name = FirstNonEmpty(version.ProductName, version.FileDescription, System.IO.Path.GetFileNameWithoutExtension(file));
            return new PluginInfo
            {
                Path = System.IO.Path.GetFullPath(file),
                Name = name,
                Vendor = FirstNonEmpty(version.CompanyName, Tr.T("unknown vendor")),
                Version = FirstNonEmpty(version.ProductVersion?.Split('+')[0], version.FileVersion, "?"),
                Hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))),
            };
        }
        catch (BadImageFormatException)
        {
            return null; // native DLL
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static string FirstNonEmpty(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? "";

    /// <summary>Loads an approved plugin and lets it register its commands and operations.</summary>
    public void Load(PluginInfo plugin, Version hostVersion, Action<string> log)
    {
        try
        {
#if BROWSER
            Type[] types = plugin.BuiltIn != null ? [plugin.BuiltIn] : Assembly.Load(File.ReadAllBytes(plugin.Path)).GetExportedTypes();
#else
            var types = new PluginLoadContext(plugin.Path).LoadFromAssemblyPath(plugin.Path).GetExportedTypes();
#endif
            var entryTypes = types
                .Where(t => typeof(IBamCamPlugin).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false } && t.GetConstructor(Type.EmptyTypes) != null)
                .ToList();
            if (entryTypes.Count == 0) throw new InvalidOperationException(Tr.T("The assembly contains no public IBamCamPlugin class."));
            var host = new Host(this, plugin, hostVersion, log);
            foreach (var type in entryTypes) ((IBamCamPlugin)Activator.CreateInstance(type)!).Initialize(host);
            plugin.State = PluginState.Loaded;
            plugin.Error = null;
        }
        catch (Exception ex)
        {
            plugin.State = PluginState.Failed;
            plugin.Error = (ex as TargetInvocationException)?.InnerException?.Message ?? ex.Message;
        }
    }

    private sealed class Host(PluginManager manager, PluginInfo plugin, Version hostVersion, Action<string> log) : IPluginHost
    {
        public Version HostVersion => hostVersion;
        public string Language => Tr.Language;

        public void AddCommand(PluginCommand command) => manager.Commands.Add(new PluginCommandEntry(plugin, command));

        public void AddOperation<TOp>(Action<ToolpathContext, TOp, Toolpath> generator) where TOp : MachineOp, new() =>
            AddOperation(generator, null);

        public void AddOperation<TOp>(Action<ToolpathContext, TOp, Toolpath> generator, string? icon) where TOp : MachineOp, new()
        {
            var sample = new TOp();
            MachineOpFactory.Register(sample.XmlName, () => new TOp());
            ToolpathGenerator.RegisterGenerator(generator);
            manager.Operations.RemoveAll(o => o.XmlName == sample.XmlName);
            manager.Operations.Add(new PluginOperationEntry(plugin, sample.XmlName, sample.DisplayType, () => new TOp(), string.IsNullOrWhiteSpace(icon) ? null : icon));
        }

        public void Log(string message) => log($"{plugin.Name}: {message}");

        public void AddImporter(FileFormat format, Func<string, CadDocument> read) =>
            manager.Importers.Add(new PluginFileFormatEntry(plugin, format, read, null));

        public void AddExporter(FileFormat format, Action<CadDocument, string> write) =>
            manager.Exporters.Add(new PluginFileFormatEntry(plugin, format, null, write));

        public void AddEntityType<TEntity>() where TEntity : ParametricEntity, new() =>
            ParametricEntities.Register(new TEntity().ParametricType, () => new TEntity());

        public void AddEntityEditor<TEntity>(Func<ICommandContext, TEntity, Task> edit) where TEntity : ParametricEntity =>
            manager.EntityEditors[typeof(TEntity)] = (context, entity) => edit(context, (TEntity)entity);

        public void AddPostMacro(string name, Func<PostMacroContext, string> evaluate) =>
            GCodePoster.RegisterMacro(name, (doc, op, args) => evaluate(new PostMacroContext(doc, op, args)));
    }

    /// <summary>
    /// Loads a plugin with its own dependencies; BamCam's own assemblies (and everything the application already
    /// loaded) are shared so that plugin types derive from the same MachineOp, Entity, ... as the application.
    /// </summary>
    private sealed class PluginLoadContext(string mainAssembly) : AssemblyLoadContext(System.IO.Path.GetFileNameWithoutExtension(mainAssembly))
    {
        private readonly AssemblyDependencyResolver _resolver = new(mainAssembly);
        private readonly string _folder = System.IO.Path.GetDirectoryName(mainAssembly)!;

        protected override Assembly? Load(AssemblyName name)
        {
            // BamCam's own assemblies and everything the application already uses: always the application's copy,
            // whatever version the plugin was built against (an installed BamCam may carry another version).
            if (name.Name is { } n && (n.StartsWith("BamCam.", StringComparison.Ordinal) || Default.Assemblies.Any(a => a.GetName().Name == n)))
                return Default.Assemblies.FirstOrDefault(a => a.GetName().Name == n) ?? Default.LoadFromAssemblyName(new AssemblyName(n));
            var path = _resolver.ResolveAssemblyToPath(name) ?? System.IO.Path.Combine(_folder, name.Name + ".dll");
            return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
        }

        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
        {
            var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
            return path != null ? LoadUnmanagedDllFromPath(path) : IntPtr.Zero;
        }
    }
}
