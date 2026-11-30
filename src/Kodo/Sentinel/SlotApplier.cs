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

/// <summary>
/// The apply path of an update (doc 46 sections 6.3 and 7.8; doc 49 "Rollout and safety"): writes a build into the inactive slot,
/// lists and signs its manifest, signs the candidate pointer, then hands the pointer to <see cref="SlotSwitcher.PromoteAsync"/>,
/// which verifies it, swaps, runs probation and rolls back on failure. The active slot is never written. A refused or failed
/// stage leaves the active pointer exactly as it was.
/// </summary>
public sealed class SlotApplier(ISentinelFileStore files, ISlotWriter writer, IRuntimeSigner signer, SlotSwitcher switcher, ISlotApplyGuard? guard = null)
{
    /// <summary>Stages <paramref name="build"/> into the inactive slot and promotes it.</summary>
    public async Task<SlotApplyResult> ApplyAsync(SlotBuild build, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(build);
        if (guard?.Refusal() is { } held)
        {
            return new SlotApplyResult(PromotionOutcome.Rejected, null, held);
        }

        string? target = InactiveSlot();
        if (target is null)
        {
            return new SlotApplyResult(PromotionOutcome.Rejected, null, "the active pointer is missing or names no known slot");
        }

        if (build.Files.Count == 0 || build.Files.ContainsKey(SentinelLayout.ManifestFileName))
        {
            return new SlotApplyResult(PromotionOutcome.Rejected, target, "the build has no files, or supplies its own manifest");
        }

        byte[] candidate = Stage(target, build);
        if (guard?.Refusal() is { } heldBeforeSwap)
        {
            // Staged but not promoted: the inactive slot holds the build, the pointer has not moved (doc 46 6.3).
            return new SlotApplyResult(PromotionOutcome.Rejected, target, heldBeforeSwap);
        }

        PromotionOutcome outcome = await switcher.PromoteAsync(candidate, cancellationToken).ConfigureAwait(false);
        return new SlotApplyResult(outcome, target, null);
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

    private byte[] Stage(string slot, SlotBuild build)
    {
        writer.ClearSlot(slot);
        List<RuntimeFileEntry> entries = [];
        foreach (string path in build.Files.Keys.OrderBy(p => p, StringComparer.Ordinal))
        {
            ReadOnlyMemory<byte> bytes = build.Files[path];
            writer.WriteSlotFile(slot, path, bytes);
            entries.Add(new RuntimeFileEntry(path, RuntimeManifestCodec.Sha256Hex(bytes.Span), bytes.Length));
        }

        var manifest = new RuntimeManifest(build.Version, slot, build.BuildId, entries);
        string manifestSignature = signer.Sign(RuntimeManifestCodec.CanonicalizeManifest(manifest));
        byte[] envelope = RuntimeManifestCodec.EncodeEnvelope(new SignedRuntimeManifest(manifest, signer.KeyId, manifestSignature));
        writer.WriteSlotFile(slot, SentinelLayout.ManifestFileName, envelope);

        var body = new SlotPointerBody(slot, RuntimeManifestCodec.Sha256Hex(envelope));
        string pointerSignature = signer.Sign(RuntimeManifestCodec.CanonicalizePointerBody(body));
        return RuntimeManifestCodec.EncodePointer(new SlotPointer(body.SlotId, body.ManifestSha256, signer.KeyId, pointerSignature));
    }
}
