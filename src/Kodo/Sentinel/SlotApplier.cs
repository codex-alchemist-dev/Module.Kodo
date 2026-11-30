using Cdax.Kodo.Runtime;

namespace Cdax.Kodo.Sentinel;

/// <summary>Signs runtime records with the update principal's key. The private key never enters Kodo; the host supplies this seam (doc 46 6.1).</summary>
public interface IRuntimeSigner
{
    /// <summary>The id of the trusted key that verifies what this signer signs.</summary>
    string KeyId { get; }

    /// <summary>The base64 signature over <paramref name="message"/>, in the algorithm the trust root names for <see cref="KeyId"/>.</summary>
    string Sign(ReadOnlySpan<byte> message);
}

/// <summary>Writes the files of a slot that is not active. Used only for the inactive slot, never for the one that is running.</summary>
public interface ISlotWriter
{
    /// <summary>Removes every file of <paramref name="slotId"/>, leaving it empty and writable.</summary>
    void ClearSlot(string slotId);

    /// <summary>Writes one slot-relative file. The path uses '/' separators.</summary>
    void WriteSlotFile(string slotId, string relativePath, ReadOnlyMemory<byte> bytes);
}

/// <summary>
/// An optional hold on the apply path, for a host that must stop updates (for example while an incident is open). Asked before a build
/// is staged and again before the pointer swap. A non-null answer is the reason code; the apply stops and the active slot is untouched.
/// </summary>
public interface ISlotApplyGuard
{
    /// <summary>Null when applying may go ahead, else a short reason code.</summary>
    string? Refusal();
}

/// <summary>A built runtime: the files a new slot will hold, produced by the host's build step (for example a server built with a new module set).</summary>
public sealed record SlotBuild(string Version, string BuildId, IReadOnlyDictionary<string, ReadOnlyMemory<byte>> Files);

/// <summary>The result of <see cref="SlotApplier.ApplyAsync"/>.</summary>
public sealed record SlotApplyResult(PromotionOutcome Outcome, string? TargetSlot, string? Reason);

/// <summary>A build written into the inactive slot, with the signed candidate pointer that selects it. Nothing has been promoted yet.</summary>
public sealed record StagedSlot(string TargetSlot, byte[] CandidatePointer);

/// <summary>
/// The staging half of an update (doc 46 sections 6.1 and 6.3): writes a build into the inactive slot, lists and signs its manifest, and signs
/// the candidate pointer. It never moves the active pointer. A host that does not run the switcher (the sentinel does) stages here and hands
/// the candidate pointer to the sentinel to promote.
/// </summary>
public sealed class SlotStager(ISentinelFileStore files, ISlotWriter writer, IRuntimeSigner signer, ISlotApplyGuard? guard = null)
{
    /// <summary>Stages <paramref name="build"/>. Returns null with <paramref name="reason"/> set when the guard holds or the build or the active pointer is unusable.</summary>
    public StagedSlot? Stage(SlotBuild build, out string? reason)
    {
        ArgumentNullException.ThrowIfNull(build);
        reason = guard?.Refusal();
        if (reason is not null)
        {
            return null;
        }

        string? target = InactiveSlot();
        if (target is null)
        {
            reason = "the active pointer is missing or names no known slot";
            return null;
        }

        if (build.Files.Count == 0 || build.Files.ContainsKey(SentinelLayout.ManifestFileName))
        {
            reason = "the build has no files, or supplies its own manifest";
            return null;
        }

        writer.ClearSlot(target);
        List<RuntimeFileEntry> entries = [];
        foreach (string path in build.Files.Keys.OrderBy(p => p, StringComparer.Ordinal))
        {
            ReadOnlyMemory<byte> bytes = build.Files[path];
            writer.WriteSlotFile(target, path, bytes);
            entries.Add(new RuntimeFileEntry(path, RuntimeManifestCodec.Sha256Hex(bytes.Span), bytes.Length));
        }

        var manifest = new RuntimeManifest(build.Version, target, build.BuildId, entries);
        string manifestSignature = signer.Sign(RuntimeManifestCodec.CanonicalizeManifest(manifest));
        byte[] envelope = RuntimeManifestCodec.EncodeEnvelope(new SignedRuntimeManifest(manifest, signer.KeyId, manifestSignature));
        writer.WriteSlotFile(target, SentinelLayout.ManifestFileName, envelope);

        var body = new SlotPointerBody(target, RuntimeManifestCodec.Sha256Hex(envelope));
        string pointerSignature = signer.Sign(RuntimeManifestCodec.CanonicalizePointerBody(body));
        return new StagedSlot(target, RuntimeManifestCodec.EncodePointer(new SlotPointer(body.SlotId, body.ManifestSha256, signer.KeyId, pointerSignature)));
    }

    private string? InactiveSlot()
    {
        byte[]? active = files.ReadRootFile(RuntimeLayout.PointerFileName);
        SlotPointer? pointer = active is null ? null : RuntimeManifestCodec.ParsePointer(active);
        return pointer?.SlotId switch
        {
            RuntimeLayout.SlotA => RuntimeLayout.SlotB,
            RuntimeLayout.SlotB => RuntimeLayout.SlotA,
            _ => null,
        };
    }
}

/// <summary>
/// The apply path of an update (doc 46 sections 6.3 and 7.8; doc 49 "Rollout and safety"): stages a build with <see cref="SlotStager"/>, then
/// hands the candidate pointer to <see cref="SlotSwitcher.PromoteAsync"/>, which verifies, swaps, runs probation and rolls back on failure.
/// The guard is asked before staging and again before the swap. The active slot is never written, and a refused stage leaves the active
/// pointer exactly as it was.
/// </summary>
public sealed class SlotApplier(ISentinelFileStore files, ISlotWriter writer, IRuntimeSigner signer, SlotSwitcher switcher, ISlotApplyGuard? guard = null)
{
    private readonly SlotStager _stager = new(files, writer, signer, guard);

    /// <summary>Stages <paramref name="build"/> into the inactive slot and promotes it.</summary>
    public async Task<SlotApplyResult> ApplyAsync(SlotBuild build, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(build);
        StagedSlot? staged = _stager.Stage(build, out string? reason);
        if (staged is null)
        {
            return new SlotApplyResult(PromotionOutcome.Rejected, null, reason);
        }

        if (guard?.Refusal() is { } heldBeforeSwap)
        {
            // Staged but not promoted: the inactive slot holds the build, the pointer has not moved (doc 46 6.3).
            return new SlotApplyResult(PromotionOutcome.Rejected, staged.TargetSlot, heldBeforeSwap);
        }

        PromotionOutcome outcome = await switcher.PromoteAsync(staged.CandidatePointer, cancellationToken).ConfigureAwait(false);
        return new SlotApplyResult(outcome, staged.TargetSlot, null);
    }
}
