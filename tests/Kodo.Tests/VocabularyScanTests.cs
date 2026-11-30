using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Cdax.Kodo.Contracts;

namespace Cdax.Kodo.Tests;

/// <summary>
/// Portability rule P-01: public names and XML docs carry no consumer vocabulary. The scan covers the names of every public
/// type and member and the whole documentation file of both shipped assemblies, as whole words, case-insensitively.
/// </summary>
public sealed partial class VocabularyScanTests
{
    /// <summary>The forbidden terms. Add a term here when a new consumer name must stay out of the library.</summary>
    private static readonly string[] _forbidden = ["bazaar", "agent", "agents", "soul", "kanban", "gc", "gateway", "codex", "alchemist"];

    /// <summary>Allowed exceptions as matched words, each with the reason. Empty: nothing needs one.</summary>
    private static readonly Dictionary<string, string> _allowList = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Assembly[] _assemblies = [typeof(KodoWireCodec).Assembly, typeof(Cdax.Kodo.Probes.ProbeRunner).Assembly];

    [Fact]
    public void Public_names_contain_no_consumer_vocabulary()
    {
        List<string> names = [];
        foreach (Type type in _assemblies.SelectMany(a => a.GetExportedTypes()))
        {
            names.Add(type.FullName ?? type.Name);
            names.AddRange(type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Select(m => type.Name + "." + m.Name));
        }

        Assert.Empty(Violations(names));
    }

    [Fact]
    public void Xml_documentation_contains_no_consumer_vocabulary()
    {
        foreach (Assembly assembly in _assemblies)
        {
            string path = Path.ChangeExtension(assembly.Location, ".xml");
            Assert.True(File.Exists(path), $"Documentation file missing: {path}");
            string text = string.Concat(XDocument.Load(path).Descendants("member").Select(m => m.Value + " " + (string?)m.Attribute("name") + "\n"));

            Assert.Empty(Violations(text.Split('\n')));
        }
    }

    [Fact]
    public void Scan_catches_a_forbidden_word_and_ignores_look_alikes()
    {
        Assert.NotEmpty(Violations(["An Agent acts for the Bazaar"]));
        Assert.NotEmpty(Violations(["PauseGateway"]));
        Assert.Empty(Violations(["Manager of agency gcc and a calendar"]));
    }

    private static IEnumerable<string> Violations(IEnumerable<string> texts)
    {
        foreach (string text in texts)
        {
            foreach (Match match in WordPattern().Matches(text))
            {
                if (_forbidden.Contains(match.Value, StringComparer.OrdinalIgnoreCase) && !_allowList.ContainsKey(match.Value))
                {
                    yield return $"'{match.Value}' in: {(text.Length > 100 ? text[..100] : text)}";
                }
            }
        }
    }

    // Splits CamelCase and punctuation so PauseGateway is seen as the words Pause and Gateway.
    [GeneratedRegex("[A-Z]+(?![a-z])|[A-Z]?[a-z]+|[0-9]+")]
    private static partial Regex WordPattern();
}
