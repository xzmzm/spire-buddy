using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;

// Resolve the references recorded in the shipped DLL. A source rebuild alone
// can hide a changed getter return type or optional method on the player's build.
internal static class BindingChecks
{
    internal static void Run(string modPath)
    {
        var gamePath = Path.GetFullPath(Environment.GetEnvironmentVariable("STS2_GAME_ASSEMBLY")
            ?? throw new ArgumentException("Set STS2_GAME_ASSEMBLY to the game's sts2.dll."));
        var gameDirectory = Path.GetDirectoryName(gamePath)!;
        var context = AssemblyLoadContext.Default;
        Assembly? Resolve(AssemblyLoadContext loader, AssemblyName name)
        {
            var path = Path.Combine(gameDirectory, name.Name + ".dll");
            return File.Exists(path) ? loader.LoadFromAssemblyPath(path) : null;
        }

        context.Resolving += Resolve;
        try
        {
            context.LoadFromAssemblyPath(gamePath);
            var module = context.LoadFromAssemblyPath(Path.GetFullPath(modPath)).ManifestModule;
            using var stream = File.OpenRead(modPath);
            using var pe = new PEReader(stream);
            var metadata = pe.GetMetadataReader();
            var types = new Dictionary<EntityHandle, Type>();
            foreach (var handle in metadata.TypeReferences)
            {
                var type = module.ResolveType(MetadataTokens.GetToken(handle));
                if (type.Assembly.GetName().Name is "sts2" or "GodotSharp")
                    types.Add(handle, type);
            }
            var members = 0;
            var failures = new List<string>();
            foreach (var handle in metadata.MemberReferences)
            {
                var member = metadata.GetMemberReference(handle);
                if (!types.TryGetValue(member.Parent, out var owner)) continue;
                try { module.ResolveMember(MetadataTokens.GetToken(handle)); members++; }
                catch (MissingMemberException error)
                {
                    failures.Add($"{owner.FullName}.{metadata.GetString(member.Name)}: {error.Message}");
                }
            }
            if (failures.Count > 0) throw new MissingMemberException(string.Join(Environment.NewLine, failures));
            if (types.Count == 0 || members == 0) throw new InvalidDataException("The DLL contains no game bindings.");
            Console.WriteLine($"PASS {types.Count} game and Godot types, {members} member references in {Path.GetFileName(modPath)}");
        }
        finally { context.Resolving -= Resolve; }
    }
}
