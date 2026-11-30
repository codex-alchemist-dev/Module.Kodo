using System.Security.Cryptography;
using Cdax.Kodo.Runtime;
using Cdax.Kodo.Sentinel;
using Cdax.Kodo.Tests.Runtime;

namespace Cdax.Kodo.Tests.Sentinel;

public sealed class SlotApplierTests
{
    private sealed class Writer(FakeSentinelFileStore store) : ISlotWriter
    {
        public void ClearSlot(string slotId) => store.Slots[slotId] = new Dictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal);

        public void WriteSlotFile(string slotId, string relativePath, ReadOnlyMemory<byte> bytes) =>
            ((Dictionary<string, ReadOnlyMemory<byte>>)store.Slots[slotId])[relativePath] = bytes;
    }

    private sealed class Signer(RSA key) : IRuntimeSigner
    {
        public string KeyId => RuntimeTestSigning.KeyId;

        public string Sign(ReadOnlySpan<byte> message) => RuntimeTestSigning.Sign(key, message);
    }

    private sealed class AsyncSigner(RSA key, bool fail = false) : IAsyncRuntimeSigner
    {
        public string KeyId => RuntimeTestSigning.KeyId;

        public async ValueTask<string> SignAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken)
        {
            await Task.Yield();
            return fail ? throw new InvalidOperationException("key service refused") : RuntimeTestSigning.Sign(key, message.Span);
        }
    }

    private static SlotBuild Build(string tag) => new(
        "0.2.0",
        "build-" + tag,
        new Dictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal) { ["kodo.dll"] = RuntimeTestSigning.Bytes("binary-" + tag), ["modules.json"] = RuntimeTestSigning.Bytes("{}") });

    private static async Task<(SentinelHarness.Rig Rig, byte[] PointerA)> ActiveA()
    {
        SentinelHarness.Rig rig = SentinelHarness.NewRig();
        byte[] pointerA = SentinelHarness.InstallSlot(rig.Store, SentinelHarness.SlotA, "a");
        rig.Store.Root[RuntimeLayout.PointerFileName] = pointerA;
        await rig.Switcher.StartAsync(TestContext.Current.CancellationToken);
        return (rig, pointerA);
    }

    [Fact]
    public async Task Build_is_staged_into_the_inactive_slot_signed_and_promoted()
    {
        (SentinelHarness.Rig rig, byte[] pointerA) = await ActiveA();
        var applier = new SlotApplier(rig.Store, new Writer(rig.Store), new Signer(RuntimeTestSigning.PrimaryKey), rig.Switcher);

        SlotApplyResult result = await applier.ApplyAsync(Build("b"), TestContext.Current.CancellationToken);

        Assert.Equal(PromotionOutcome.Promoted, result.Outcome);
        Assert.Equal(SentinelHarness.SlotB, result.TargetSlot);
        Assert.Equal(SentinelHarness.SlotB, rig.Switcher.Status.ActiveSlot);
        Assert.Equal(pointerA, rig.Store.Root[RuntimeLayout.PreviousPointerFileName]);
        Assert.Contains(SentinelLayout.ManifestFileName, rig.Store.Slots[SentinelHarness.SlotB].Keys);
    }

    [Fact]
    public async Task Build_signed_by_an_untrusted_key_is_rejected_and_the_active_pointer_does_not_move()
    {
        (SentinelHarness.Rig rig, byte[] pointerA) = await ActiveA();
        var applier = new SlotApplier(rig.Store, new Writer(rig.Store), new Signer(RuntimeTestSigning.OtherKey), rig.Switcher);

        SlotApplyResult result = await applier.ApplyAsync(Build("b"), TestContext.Current.CancellationToken);

        Assert.Equal(PromotionOutcome.Rejected, result.Outcome);
        Assert.Equal(pointerA, rig.Store.Root[RuntimeLayout.PointerFileName]);
        Assert.Equal(SentinelHarness.SlotA, rig.Switcher.Status.ActiveSlot);
    }

    [Fact]
    public async Task Active_slot_files_are_never_written()
    {
        (SentinelHarness.Rig rig, _) = await ActiveA();
        Dictionary<string, ReadOnlyMemory<byte>> before = new(rig.Store.Slots[SentinelHarness.SlotA]);
        var applier = new SlotApplier(rig.Store, new Writer(rig.Store), new Signer(RuntimeTestSigning.PrimaryKey), rig.Switcher);

        await applier.ApplyAsync(Build("b"), TestContext.Current.CancellationToken);

        Assert.Equal(before.Keys.Order(StringComparer.Ordinal), rig.Store.Slots[SentinelHarness.SlotA].Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Missing_pointer_or_empty_build_is_rejected_without_writing()
    {
        SentinelHarness.Rig rig = SentinelHarness.NewRig();
        var applier = new SlotApplier(rig.Store, new Writer(rig.Store), new Signer(RuntimeTestSigning.PrimaryKey), rig.Switcher);
        Assert.Equal(PromotionOutcome.Rejected, (await applier.ApplyAsync(Build("b"), TestContext.Current.CancellationToken)).Outcome);

        (SentinelHarness.Rig active, _) = await ActiveA();
        var applier2 = new SlotApplier(active.Store, new Writer(active.Store), new Signer(RuntimeTestSigning.PrimaryKey), active.Switcher);
        var empty = new SlotBuild("0.2.0", "x", new Dictionary<string, ReadOnlyMemory<byte>>());
        Assert.Equal(PromotionOutcome.Rejected, (await applier2.ApplyAsync(empty, TestContext.Current.CancellationToken)).Outcome);
        Assert.False(active.Store.Slots.ContainsKey(SentinelHarness.SlotB));
    }

    private sealed class Guard(params string?[] answers) : ISlotApplyGuard
    {
        private int _i;

        public string? Refusal() => answers[Math.Min(_i++, answers.Length - 1)];
    }

    [Fact]
    public async Task Guard_refusal_before_staging_writes_nothing()
    {
        (SentinelHarness.Rig rig, byte[] pointerA) = await ActiveA();
        var applier = new SlotApplier(rig.Store, new Writer(rig.Store), new Signer(RuntimeTestSigning.PrimaryKey), rig.Switcher, new Guard("held"));

        SlotApplyResult result = await applier.ApplyAsync(Build("b"), TestContext.Current.CancellationToken);

        Assert.Equal(("held", PromotionOutcome.Rejected), (result.Reason, result.Outcome));
        Assert.False(rig.Store.Slots.ContainsKey(SentinelHarness.SlotB));
        Assert.Equal(pointerA, rig.Store.Root[RuntimeLayout.PointerFileName]);
    }

    [Fact]
    public async Task Guard_refusal_before_the_swap_leaves_the_pointer_where_it_was()
    {
        (SentinelHarness.Rig rig, byte[] pointerA) = await ActiveA();
        var applier = new SlotApplier(rig.Store, new Writer(rig.Store), new Signer(RuntimeTestSigning.PrimaryKey), rig.Switcher, new Guard(null, "held"));

        SlotApplyResult result = await applier.ApplyAsync(Build("b"), TestContext.Current.CancellationToken);

        Assert.Equal("held", result.Reason);
        Assert.Equal(pointerA, rig.Store.Root[RuntimeLayout.PointerFileName]);
        Assert.Equal(SentinelHarness.SlotA, rig.Switcher.Status.ActiveSlot);
    }

    [Fact]
    public async Task Stager_writes_the_inactive_slot_and_returns_a_pointer_without_moving_the_active_one()
    {
        (SentinelHarness.Rig rig, byte[] pointerA) = await ActiveA();
        var stager = new SlotStager(rig.Store, new Writer(rig.Store), new Signer(RuntimeTestSigning.PrimaryKey));

        StagedSlot? staged = stager.Stage(Build("b"), out string? reason);

        Assert.NotNull(staged);
        Assert.Null(reason);
        Assert.Equal(SentinelHarness.SlotB, staged!.TargetSlot);
        Assert.Equal(pointerA, rig.Store.Root[RuntimeLayout.PointerFileName]);
        Assert.Equal(PromotionOutcome.Promoted, await rig.Switcher.PromoteAsync(staged.CandidatePointer, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Stager_refuses_when_the_guard_holds_and_writes_nothing()
    {
        SentinelHarness.Rig rig = SentinelHarness.NewRig();
        var stager = new SlotStager(rig.Store, new Writer(rig.Store), new Signer(RuntimeTestSigning.PrimaryKey), new Guard("held"));
        Assert.Null(stager.Stage(Build("b"), out string? reason));
        Assert.Equal("held", reason);
        Assert.Empty(rig.Store.Slots);
    }

    [Fact]
    public async Task An_async_signer_stages_and_the_build_promotes()
    {
        (SentinelHarness.Rig rig, byte[] pointerA) = await ActiveA();
        var applier = new SlotApplier(rig.Store, new Writer(rig.Store), new AsyncSigner(RuntimeTestSigning.PrimaryKey), rig.Switcher);

        SlotApplyResult result = await applier.ApplyAsync(Build("b"), TestContext.Current.CancellationToken);

        Assert.Equal(PromotionOutcome.Promoted, result.Outcome);
        Assert.Equal(SentinelHarness.SlotB, rig.Switcher.Status.ActiveSlot);
        Assert.Equal(pointerA, rig.Store.Root[RuntimeLayout.PreviousPointerFileName]);
    }

    [Fact]
    public async Task An_async_signer_that_refuses_leaves_the_active_pointer_alone_and_the_error_surfaces()
    {
        (SentinelHarness.Rig rig, byte[] pointerA) = await ActiveA();
        var stager = new SlotStager(rig.Store, new Writer(rig.Store), new AsyncSigner(RuntimeTestSigning.PrimaryKey, fail: true));

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await stager.StageAsync(Build("b"), TestContext.Current.CancellationToken));

        Assert.Equal(pointerA, rig.Store.Root[RuntimeLayout.PointerFileName]);
        Assert.Equal(SentinelHarness.SlotA, rig.Switcher.Status.ActiveSlot);
    }
}
