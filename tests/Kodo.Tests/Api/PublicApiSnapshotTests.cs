using System.Reflection;
using Cdax.Kodo.Contracts;

namespace Cdax.Kodo.Tests.Api;

/// <summary>
/// Pins the public API: every exported type of the library and the contracts assembly, with its public member names, against
/// <c>Api/PublicApi.txt</c>. A change to the surface shows up as a diff of that file. Regenerate it on purpose with the
/// environment variable <c>KODO_UPDATE_API_SNAPSHOT=1</c> and review the diff.
/// </summary>
public sealed class PublicApiSnapshotTests
{
    private static readonly Assembly[] _assemblies = [typeof(KodoWireCodec).Assembly, typeof(Cdax.Kodo.Probes.ProbeRunner).Assembly];

    [Fact]
    public void Public_surface_matches_the_snapshot()
    {
        string actual = Build();
        string baseline = Path.Combine(AppContext.BaseDirectory, "Api", "PublicApi.txt");
        string? update = Environment.GetEnvironmentVariable("KODO_UPDATE_API_SNAPSHOT");
        if (update == "1")
        {
            string source = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Api", "PublicApi.txt"));
            File.WriteAllText(source, actual);
            return;
        }

        Assert.Equal(File.ReadAllText(baseline).ReplaceLineEndings("\n"), actual);
    }

    private static string Build()
    {
        List<string> lines = [];
        foreach (Type type in _assemblies.SelectMany(a => a.GetExportedTypes()).OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            lines.Add(type.FullName!);
            foreach (string member in type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                         .Where(m => m.MemberType != MemberTypes.NestedType)
                         .Select(m => "  " + m.MemberType + " " + m.Name)
                         .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            {
                lines.Add(member);
            }
        }

        return string.Join('\n', lines) + "\n";
    }
}
