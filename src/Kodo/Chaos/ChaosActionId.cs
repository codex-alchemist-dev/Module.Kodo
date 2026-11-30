using System.Diagnostics.CodeAnalysis;

namespace Cdax.Kodo.Chaos;

/// <summary>
/// The name of one chaos action (a fault an injector can cause), such as <c>kill-module</c>. The set of actions is open: Kodo ships
/// only generic built-ins (<see cref="KillModule"/> and the others on this type) and a host adds its own through
/// <see cref="ChaosActionCatalogue.Register(ChaosActionId)"/>. A plan may use only actions its catalogue holds.
/// </summary>
/// <remarks>
/// The text is lowercase letters, digits and hyphens, starting with a letter, at most 64 characters. Equality and ordering are
/// ordinal on the text. The default value is not valid and is never in a catalogue.
/// </remarks>
public readonly struct ChaosActionId : IEquatable<ChaosActionId>, IComparable<ChaosActionId>
{
    private const int _maxLength = 64;
    private readonly string? _value;

    private ChaosActionId(string value) => _value = value;

    /// <summary>The action text, or an empty string for the default (invalid) value.</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>True when this is a created id, not the default value.</summary>
    public bool IsValid => _value is not null;

    /// <summary>Kill a module.</summary>
    public static ChaosActionId KillModule { get; } = new("kill-module");

    /// <summary>Slow a dependency down.</summary>
    public static ChaosActionId SlowDependency { get; } = new("slow-dependency");

    /// <summary>Drop wire frames.</summary>
    public static ChaosActionId DropFrames { get; } = new("drop-frames");

    /// <summary>Fill a disk.</summary>
    public static ChaosActionId FillDisk { get; } = new("fill-disk");

    /// <summary>Skew the clock.</summary>
    public static ChaosActionId SkewClock { get; } = new("skew-clock");

    /// <summary>Corrupt one slot copy. Sandbox only, always.</summary>
    public static ChaosActionId CorruptSlotCopy { get; } = new("corrupt-slot-copy");

    /// <summary>Creates an id from its text. Throws <see cref="FormatException"/> when the text is not valid.</summary>
    public static ChaosActionId Parse(string text) =>
        TryParse(text, out ChaosActionId id) ? id : throw new FormatException($"'{text}' is not a valid chaos action id.");

    /// <summary>Creates an id from its text; false when the text is not valid.</summary>
    public static bool TryParse(string? text, out ChaosActionId id)
    {
        id = default;
        if (string.IsNullOrEmpty(text) || text.Length > _maxLength || text[0] is < 'a' or > 'z')
        {
            return false;
        }

        foreach (char c in text)
        {
            if (c is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'))
            {
                return false;
            }
        }

        id = new ChaosActionId(text);
        return true;
    }

    /// <inheritdoc />
    public bool Equals(ChaosActionId other) => string.Equals(_value, other._value, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals([NotNullWhen(true)] object? obj) => obj is ChaosActionId other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => _value is null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

    /// <inheritdoc />
    public int CompareTo(ChaosActionId other) => string.CompareOrdinal(_value, other._value);

    /// <summary>The action text.</summary>
    public override string ToString() => Value;

    /// <summary>Equality operator.</summary>
    public static bool operator ==(ChaosActionId left, ChaosActionId right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(ChaosActionId left, ChaosActionId right) => !left.Equals(right);

    /// <summary>Less-than by <see cref="CompareTo"/>.</summary>
    public static bool operator <(ChaosActionId left, ChaosActionId right) => left.CompareTo(right) < 0;

    /// <summary>Less-than-or-equal by <see cref="CompareTo"/>.</summary>
    public static bool operator <=(ChaosActionId left, ChaosActionId right) => left.CompareTo(right) <= 0;

    /// <summary>Greater-than by <see cref="CompareTo"/>.</summary>
    public static bool operator >(ChaosActionId left, ChaosActionId right) => left.CompareTo(right) > 0;

    /// <summary>Greater-than-or-equal by <see cref="CompareTo"/>.</summary>
    public static bool operator >=(ChaosActionId left, ChaosActionId right) => left.CompareTo(right) >= 0;
}

/// <summary>The chaos actions a host knows. A plan is valid only when every experiment's action is in the catalogue.</summary>
public interface IChaosActionCatalogue
{
    /// <summary>The actions, in ordinal order.</summary>
    IReadOnlyCollection<ChaosActionId> Actions { get; }

    /// <summary>True when the action is in the catalogue.</summary>
    bool Contains(ChaosActionId action);
}

/// <summary>
/// The default catalogue. A new one holds only the generic built-ins (<see cref="ChaosActionId.KillModule"/>,
/// <see cref="ChaosActionId.SlowDependency"/>, <see cref="ChaosActionId.DropFrames"/>, <see cref="ChaosActionId.FillDisk"/>,
/// <see cref="ChaosActionId.SkewClock"/>, <see cref="ChaosActionId.CorruptSlotCopy"/>). A host registers more at start-up.
/// </summary>
public sealed class ChaosActionCatalogue : IChaosActionCatalogue
{
    private readonly Lock _gate = new();
    private readonly SortedSet<ChaosActionId> _actions =
    [
        ChaosActionId.KillModule,
        ChaosActionId.SlowDependency,
        ChaosActionId.DropFrames,
        ChaosActionId.FillDisk,
        ChaosActionId.SkewClock,
        ChaosActionId.CorruptSlotCopy,
    ];

    /// <inheritdoc />
    public IReadOnlyCollection<ChaosActionId> Actions
    {
        get
        {
            lock (_gate)
            {
                return [.. _actions];
            }
        }
    }

    /// <summary>Adds an action and returns it. Adding one already present is a no-op. The default (invalid) id throws.</summary>
    public ChaosActionId Register(ChaosActionId action)
    {
        if (!action.IsValid)
        {
            throw new ArgumentException("The default chaos action id is not valid.", nameof(action));
        }

        lock (_gate)
        {
            _actions.Add(action);
        }

        return action;
    }

    /// <summary>Parses and adds an action, such as <c>pause-service</c>. Throws <see cref="FormatException"/> for a bad name.</summary>
    public ChaosActionId Register(string name) => Register(ChaosActionId.Parse(name));

    /// <inheritdoc />
    public bool Contains(ChaosActionId action)
    {
        lock (_gate)
        {
            return action.IsValid && _actions.Contains(action);
        }
    }
}
