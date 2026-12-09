using YamlDotNet.RepresentationModel;
using static Ysak.Workspaces.WorkspaceFiles;

namespace Ysak.Workspaces;

public sealed class WorkspaceService : IWorkspaceService
{
    private sealed record SolutionDocument(int Version, string[] MaterialRoots, DomainInfo[] Domains);
    private sealed record ProjectMetadata(int Version, string Module, string? Domain, int[] ClassIds);
    private readonly IReadOnlyDictionary<string, IProjectTemplate> templates;

    public WorkspaceService() : this([]) { }
    public WorkspaceService(IEnumerable<IProjectTemplate> templates) =>
        this.templates = templates.ToDictionary(t => t.Module, StringComparer.OrdinalIgnoreCase);

    public WorkspaceSnapshot CreateSolution(string file)
    {
        file = SolutionFile(file);
        return WithLock(file, () =>
        {
            string root = Path.GetDirectoryName(file)!;
            Directory.CreateDirectory(root);
            if (Directory.EnumerateFiles(root, "*.yaskx").Any())
                throw new IOException($"A solution already exists in {root}.");
            Write(file, new SolutionDocument(1, [], []), replace: false);
            return Snapshot(file);
        });
    }

    public WorkspaceSnapshot InspectSolution(string file)
    {
        file = SolutionFile(file);
        return WithLock(file, () => Snapshot(file));
    }

    private static WorkspaceSnapshot Snapshot(string file)
    {
        string root = Path.GetDirectoryName(file)!;
        var document = Load(file);
        var domains = AbsoluteDomains(root, document);
        var projects = new List<ProjectInfo>();
        var nested = new List<string>();
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.TryPop(out string? directory))
        {
            if (!Paths.Equals(directory, root))
            {
                var boundaries = Directory.GetFiles(directory, "*.yaskx");
                if (boundaries.Length > 0)
                {
                    nested.AddRange(boundaries);
                    continue;
                }
            }
            string[] projectFiles = Directory.GetFiles(directory, "*.ysak");
            foreach (string project in projectFiles)
            {
                if (IsLink(project)) continue;
                try { projects.Add(Describe(file, project, domains)); }
                catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException
                    or System.Text.Json.JsonException or UnauthorizedAccessException)
                {
                    projects.Add(new(project, null, null, null, [], [$"WARNING: {ex.Message}"]));
                }
            }
            foreach (string child in Directory.EnumerateDirectories(directory))
            {
                string name = Path.GetFileName(child);
                if (!IsLink(child) && !ReservedFolder(name)
                    && !(projectFiles.Length > 0 && Paths.Equals(name, "datasets")))
                    pending.Push(child);
            }
        }
        return new(file, document.MaterialRoots.Select(path => Resolve(root, path)).ToArray(),
            domains, projects.OrderBy(p => p.File, Paths).ToArray(), nested.Order(Paths).ToArray());
    }

    public WorkspaceSnapshot AddRoot(string file, string root)
    {
        file = SolutionFile(file);
        return WithLock(file, () =>
        {
            var document = Load(file);
            string parent = Path.GetDirectoryName(file)!;
            string path = Resolve(parent, root);
            if (!Directory.Exists(path)) throw new DirectoryNotFoundException(path);
            if (!document.MaterialRoots.Any(item => Paths.Equals(Resolve(parent, item), path)))
                Write(file, document with { MaterialRoots = [.. document.MaterialRoots, Path.GetRelativePath(parent, path)] }, true);
            return Snapshot(file);
        });
    }

    public WorkspaceSnapshot CreateDomain(string file, string folder, string name, Dictionary<int, string> classes) =>
        AddDomain(file, folder, name, classes, null, []);

    public WorkspaceSnapshot CreateProjectDomain(string file, string projectFile, string name, Dictionary<int, string> classes, int[] classIds)
    {
        ValidateName(name, nameof(name));
        ArgumentException.ThrowIfNullOrWhiteSpace(projectFile);
        return AddDomain(file, name, name, classes, projectFile, classIds);
    }

    private WorkspaceSnapshot AddDomain(string file, string folder, string name, Dictionary<int, string> classes,
        string? projectFile, int[] classIds)
    {
        file = SolutionFile(file);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ValidateClasses(classes);
        return WithLock(file, () =>
        {
            var document = Load(file);
            string parent = Path.GetDirectoryName(file)!;
            string path = Resolve(parent, folder);
            CheckDirectory(path, file);
            if (document.Domains.Any(d => Paths.Equals(Resolve(parent, d.Folder), path)))
                throw new InvalidOperationException($"Domain already registered: {path}");
            var domain = new DomainInfo(Path.GetRelativePath(parent, path), name, new(classes));
            var project = projectFile is null ? null : Inspect(file, projectFile);
            var binding = project is null ? null : Binding(project, domain, classIds);
            bool existingFolder = Directory.Exists(path);
            bool published = false;
            try
            {
                Directory.CreateDirectory(path);
                Write(file, document with { Domains = [.. document.Domains, domain] }, true);
                published = true;
                if (binding is not null) Write(project!.File + ".workspace.json", binding, true);
            }
            catch
            {
                if (published) Write(file, document, true);
                if (!existingFolder && Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
                    Directory.Delete(path);
                throw;
            }
            return Snapshot(file);
        });
    }

    public WorkspaceSnapshot CreateProject(string file, string domainFolder, string name, string task,
        string module, int[] classIds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(domainFolder);
        return AddProject(file, domainFolder, name, task, module, classIds);
    }

    public WorkspaceSnapshot CreateUnconfiguredProject(string file, string name, string task, string module) =>
        AddProject(file, null, name, task, module, []);

    private WorkspaceSnapshot AddProject(string file, string? domainFolder, string name, string task,
        string module, int[] classIds)
    {
        file = SolutionFile(file);
        ArgumentException.ThrowIfNullOrWhiteSpace(task);
        ArgumentException.ThrowIfNullOrWhiteSpace(module);
        ValidateName(name, nameof(name));
        if (!templates.TryGetValue(module, out var template))
            throw new ArgumentException($"No project template registered for module '{module}'.", nameof(module));
        if (!template.Tasks.Any(option => option.Id == task))
            throw new ArgumentException($"Unsupported task '{task}' for template '{module}'.", nameof(task));
        return WithLock(file, () =>
        {
            string parent = Path.GetDirectoryName(file)!;
            var domains = AbsoluteDomains(parent, Load(file));
            string folder = domainFolder is null ? parent : Resolve(parent, domainFolder);
            CheckDirectory(folder, file);
            if (domainFolder is not null)
            {
                var domain = domains.SingleOrDefault(d => Paths.Equals(d.Folder, folder))
                    ?? throw new ArgumentException($"Unknown domain: {domainFolder}");
                ValidateSelection(domain, classIds);
            }
            if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(folder);
            string target = Path.Combine(folder, name);
            CheckDirectory(target, file);
            if (Directory.Exists(target) || File.Exists(target)) throw new IOException($"Project path exists: {target}");
            string yaml = template.CreateYaml(name, task);
            if (!string.Equals(ReadTask(yaml), task, StringComparison.Ordinal))
                throw new InvalidDataException($"Template for '{module}' did not produce the requested task '{task}'.");
            string stage = Path.Combine(folder, ".ysak-staging-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                string stagedFile = Path.Combine(stage, name + ".ysak");
                File.WriteAllText(stagedFile, yaml);
                Write(stagedFile + ".workspace.json",
                    new ProjectMetadata(1, template.Module, domainFolder is null ? null : Path.GetRelativePath(parent, folder), classIds), false);
                Directory.Move(stage, target);
            }
            finally
            {
                if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
            }
            return Snapshot(file);
        });
    }

    public WorkspaceSnapshot BindProject(string file, string projectFile, string domainFolder, int[] classIds)
    {
        file = SolutionFile(file);
        return WithLock(file, () =>
        {
            string root = Path.GetDirectoryName(file)!;
            string folder = Resolve(root, domainFolder);
            CheckDirectory(folder, file);
            if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(folder);
            var domain = Load(file).Domains.SingleOrDefault(d => Paths.Equals(Resolve(root, d.Folder), folder))
                ?? throw new ArgumentException($"Unknown domain: {domainFolder}", nameof(domainFolder));
            var project = Inspect(file, projectFile);
            Write(project.File + ".workspace.json", Binding(project, domain, classIds), true);
            return Snapshot(file);
        });
    }

    private ProjectMetadata Binding(ProjectInfo project, DomainInfo domain, int[] classIds)
    {
        ValidateSelection(domain, classIds);
        if (project.Task is null) throw new InvalidDataException($"Project task is missing: {project.File}");
        string? module = project.Module;
        if (module is null)
        {
            var matches = templates.Values.Where(t => t.Tasks.Any(option => option.Id == project.Task)).ToArray();
            if (matches.Length != 1)
                throw new InvalidDataException($"Expected one registered module for '{project.Task}', found {matches.Length}: {project.File}");
            module = matches[0].Module;
        }
        return new(1, module, domain.Folder, classIds);
    }

    public ProjectInfo InspectProject(string file, string projectFile)
    {
        file = SolutionFile(file);
        return WithLock(file, () => Inspect(file, projectFile));
    }

    private static ProjectInfo Inspect(string file, string projectFile)
    {
        string parent = Path.GetDirectoryName(file)!;
        string path = Resolve(parent, projectFile);
        if (!Path.GetExtension(path).Equals(".ysak", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Expected a .ysak project file.");
        CheckDirectory(Path.GetDirectoryName(path)!, file);
        if (IsLink(path)) throw new IOException($"Linked project file: {path}");
        return Describe(file, path, AbsoluteDomains(parent, Load(file)));
    }

    private static string SolutionFile(string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        if (!Path.GetExtension(file).Equals(".yaskx", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Expected a .yaskx solution file.", nameof(file));
        return Path.GetFullPath(file);
    }

    private static SolutionDocument Load(string file)
    {
        if (IsLink(file)) throw new IOException($"Linked solution file: {file}");
        var document = Read<SolutionDocument>(file);
        if (document.Version != 1) throw new InvalidDataException($"Unsupported solution version {document.Version}.");
        return document;
    }

    private static DomainInfo[] AbsoluteDomains(string root, SolutionDocument document)
    {
        var domains = document.Domains.Select(d => d with { Folder = Resolve(root, d.Folder) }).ToArray();
        foreach (var domain in domains)
        {
            if (!Contains(root, domain.Folder)) throw new InvalidDataException($"Domain outside solution: {domain.Folder}");
            ValidateClasses(domain.Classes);
        }
        return domains;
    }

    private static ProjectInfo Describe(string file, string projectFile, DomainInfo[] domains)
    {
        string metadataFile = projectFile + ".workspace.json";
        string? task;
        try { task = ReadTask(File.ReadAllText(projectFile)); }
        catch (YamlDotNet.Core.YamlException ex) { throw new InvalidDataException($"Invalid YAML: {projectFile}", ex); }
        if (!File.Exists(metadataFile))
        {
            var inferred = domains.Where(d => Contains(d.Folder, projectFile)).MaxBy(d => d.Folder.Length);
            return new(projectFile, inferred?.Folder, task, null, [], ["WARNING: Project has no registered module or class selection."]);
        }
        if (IsLink(metadataFile)) throw new IOException($"Linked project metadata: {metadataFile}");
        var metadata = Read<ProjectMetadata>(metadataFile);
        if (metadata.Version != 1) throw new InvalidDataException($"Unsupported project metadata version: {metadataFile}");
        if (metadata.Domain is null)
        {
            if (metadata.ClassIds.Length != 0) throw new InvalidDataException($"Project has classes without a domain: {metadataFile}");
            return new(projectFile, null, task, metadata.Module, [], []);
        }
        string registered = Resolve(Path.GetDirectoryName(file)!, metadata.Domain);
        var domain = domains.SingleOrDefault(d => Paths.Equals(d.Folder, registered));
        if (domain is null)
            throw new InvalidDataException($"Invalid domain for {projectFile}: {registered}");
        ValidateSelection(domain, metadata.ClassIds);
        string[] warnings = metadata.ClassIds.Length < domain.Classes.Count
            ? ["WARNING: The project selects a subset of the domain classes."] : [];
        return new(projectFile, domain.Folder, task, metadata.Module, metadata.ClassIds, warnings);
    }

    private static string? ReadTask(string yaml)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));
        if (stream.Documents.Count != 1 || stream.Documents[0].RootNode is not YamlMappingNode project)
            throw new InvalidDataException("Expected a single YAML project mapping.");
        var section = project.Children.TryGetValue("train", out var train) && train is YamlMappingNode nested
            ? nested : project;
        return section.Children.TryGetValue("task", out var task) && task is YamlScalarNode value ? value.Value : null;
    }

    private static void ValidateClasses(Dictionary<int, string> classes)
    {
        ArgumentNullException.ThrowIfNull(classes);
        if (classes.Count == 0 || classes.Any(c => c.Key < 0 || string.IsNullOrWhiteSpace(c.Value))
            || classes.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != classes.Count)
            throw new ArgumentException("Domain classes require distinct names and non-negative IDs.", nameof(classes));
    }

    private static void ValidateSelection(DomainInfo domain, int[] ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Length == 0 || ids.Any(id => !domain.Classes.ContainsKey(id)) || ids.Distinct().Count() != ids.Length)
            throw new ArgumentException("Choose one or more distinct class IDs from the domain dictionary.", nameof(ids));
    }
}
