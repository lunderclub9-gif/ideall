using Ideal.Contracts;
using Ideal.Sync;
using Xunit;

namespace Ideal.Tests;

public sealed class SyncTests
{
    private static PushOperation Create(string id, string title, string opId) => new()
    {
        OpId = opId,
        EntityId = id,
        Op = "create",
        BaseRev = 0,
        DeviceId = "device-a",
        Title = title
    };

    [Fact]
    public void Create_assigns_rev_one_and_increasing_seq()
    {
        using var db = new TempDatabase();
        var sync = new SyncService(db.Documents);

        var first = sync.Push(new[] { Create("d1", "Un", "op1") });
        var second = sync.Push(new[] { Create("d2", "Deux", "op2") });

        Assert.Equal("applied", first.Results[0].Status);
        Assert.Equal(1, first.Results[0].Rev);
        Assert.True(second.Results[0].Seq > first.Results[0].Seq);
    }

    [Fact]
    public void Replayed_operation_is_idempotent()
    {
        using var db = new TempDatabase();
        var sync = new SyncService(db.Documents);

        sync.Push(new[] { Create("d1", "Un", "op1") });
        var replay = sync.Push(new[] { Create("d1", "Un", "op1") });

        Assert.Equal("duplicate", replay.Results[0].Status);
        Assert.Equal(1, db.Documents.Count());
    }

    [Fact]
    public void Stale_base_rev_creates_conflict_and_never_overwrites()
    {
        using var db = new TempDatabase();
        var sync = new SyncService(db.Documents);

        sync.Push(new[] { Create("d1", "Titre initial", "op1") });

        var update = new PushOperation
        {
            OpId = "op2",
            EntityId = "d1",
            Op = "update",
            BaseRev = 1,
            DeviceId = "device-b",
            Title = "Titre modifié"
        };
        var applied = sync.Push(new[] { update });
        Assert.Equal("applied", applied.Results[0].Status);
        Assert.Equal(2, applied.Results[0].Rev);

        // A second device that still believes rev 1 must not win.
        var stale = new PushOperation
        {
            OpId = "op3",
            EntityId = "d1",
            Op = "update",
            BaseRev = 1,
            DeviceId = "device-c",
            Title = "Écrasement"
        };
        var conflict = sync.Push(new[] { stale });

        Assert.Equal("conflict", conflict.Results[0].Status);
        Assert.Equal(ErrorCodes.Conflict, conflict.Results[0].Code);
        Assert.Equal("Titre modifié", db.Documents.Get("d1")!.Title);
        Assert.Equal(1, db.Documents.CountConflicts());
    }

    [Fact]
    public void Pull_returns_changes_in_ascending_seq_and_respects_cursor()
    {
        using var db = new TempDatabase();
        var sync = new SyncService(db.Documents);

        for (var i = 0; i < 5; i++)
            sync.Push(new[] { Create($"d{i}", $"Doc {i}", $"op{i}") });

        var firstPage = sync.Pull(0, 3);
        Assert.Equal(3, firstPage.Changes.Count);
        Assert.True(firstPage.HasMore);
        Assert.True(firstPage.Changes[0].Seq < firstPage.Changes[1].Seq);

        var secondPage = sync.Pull(firstPage.NextSeq, 3);
        Assert.Equal(2, secondPage.Changes.Count);
        Assert.False(secondPage.HasMore);
        Assert.All(secondPage.Changes, c => Assert.True(c.Seq > firstPage.NextSeq));
    }

    [Fact]
    public void Delete_produces_tombstone_change_and_clears_record()
    {
        using var db = new TempDatabase();
        var sync = new SyncService(db.Documents);

        sync.Push(new[] { Create("d1", "À supprimer", "op1") });
        var deleted = sync.Push(new[]
        {
            new PushOperation { OpId = "op2", EntityId = "d1", Op = "delete", BaseRev = 1, DeviceId = "device-a" }
        });

        Assert.Equal("applied", deleted.Results[0].Status);
        Assert.Equal(0, db.Documents.Count());
        Assert.NotNull(db.Documents.Get("d1")!.DeletedAt);
    }

    [Fact]
    public void Missing_fields_are_rejected_not_silently_accepted()
    {
        using var db = new TempDatabase();
        var sync = new SyncService(db.Documents);

        var result = sync.Push(new[] { new PushOperation { OpId = "", EntityId = "", Op = "create" } });

        Assert.Equal("rejected", result.Results[0].Status);
        Assert.Equal(ErrorCodes.Validation, result.Results[0].Code);
    }
}
