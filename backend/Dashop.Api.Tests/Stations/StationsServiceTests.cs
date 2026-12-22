using Dashop.Api.Dtos.Stations;
using Dashop.Api.Exceptions;
using Dashop.Api.Models;
using Dashop.Api.Services.Stations;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Dashop.Api.Tests.Stations;

public sealed class StationsServiceTests : IAsyncLifetime
{
    private readonly ServiceDb _db = new();
    private StationsService _stations = null!;

    public async Task InitializeAsync()
    {
        await _db.InitializeAsync();
        _stations = new StationsService(_db.Factory);
    }

    public Task DisposeAsync() => _db.DisposeAsync();

    [Fact]
    public async Task GetStations_Blocked_ReturnsOnlyBlocked()
    {
        await SaveAsync(TestData.BlockedStation("s-1"), TestData.ReleasedStation("s-2", DateTime.UtcNow.AddHours(2)));

        var result = await _stations.GetStationsAsync("blocked");

        Assert.Equal(["s-1"], result.Select(station => station.Id));
        Assert.All(result, station => Assert.Equal(StationStatus.Blocked, station.Status));
    }

    [Fact]
    public async Task GetStations_Released_ReturnsOnlyReleased()
    {
        await SaveAsync(TestData.BlockedStation("s-1"), TestData.ReleasedStation("s-2", DateTime.UtcNow.AddHours(2)));

        var result = await _stations.GetStationsAsync("released");

        Assert.Equal(["s-2"], result.Select(station => station.Id));
        Assert.All(result, station => Assert.Equal(StationStatus.TemporarilyReleased, station.Status));
        Assert.NotNull(result[0].ReleasedUntil);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nope")]
    public async Task GetStations_MissingOrInvalidStatus_Throws400(string? status)
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() => _stations.GetStationsAsync(status));
        Assert.Equal(StatusCodes.Status400BadRequest, ex.StatusCode);
    }

    [Fact]
    public async Task GetStations_ExpiredRelease_ReturnsToBlocked()
    {
        await SaveAsync(TestData.ReleasedStation("s-1", DateTime.UtcNow.AddHours(-1)));

        var blocked = await _stations.GetStationsAsync("blocked");
        var released = await _stations.GetStationsAsync("released");

        Assert.Equal(["s-1"], blocked.Select(station => station.Id));
        Assert.Empty(released);
        await using var db = _db.Open();
        var stored = Assert.Single(await db.Stations.ToListAsync());
        Assert.Equal(StationStatus.Blocked, stored.Status);
        Assert.Null(stored.ReleasedUntil);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    public async Task ReleaseStations_AllowedDurations_ReleasesAndMessages(int hours)
    {
        await SaveAsync(TestData.BlockedStation("s-1"));
        var before = DateTime.UtcNow;

        var result = Assert.Single(await _stations.ReleaseStationsAsync(new ReleaseStationsRequest
        {
            Ids = ["s-1"],
            DurationHours = hours
        }));

        Assert.Equal(StationStatus.TemporarilyReleased, result.Status);
        Assert.NotNull(result.ReleasedUntil);
        Assert.InRange(result.ReleasedUntil!.Value, before.AddHours(hours).AddMinutes(-1), before.AddHours(hours).AddMinutes(1));

        await using var db = _db.Open();
        var stored = Assert.Single(await db.Stations.ToListAsync());
        Assert.Equal(StationStatus.TemporarilyReleased, stored.Status);
        Assert.Equal(result.ReleasedUntil, stored.ReleasedUntil);

        var message = Assert.Single(await db.Messages.ToListAsync());
        Assert.Equal("1 Station released", message.Text);
        Assert.Equal("info", message.Type);
    }

    [Fact]
    public async Task ReleaseStations_MultipleIds_AppendsPluralMessage()
    {
        await SaveAsync(TestData.BlockedStation("s-1"), TestData.BlockedStation("s-2"));

        var result = await _stations.ReleaseStationsAsync(new ReleaseStationsRequest
        {
            Ids = ["s-1", "s-2"],
            DurationHours = 1
        });

        Assert.Equal(2, result.Count);
        await using var db = _db.Open();
        Assert.Equal("2 Stations released", Assert.Single(await db.Messages.ToListAsync()).Text);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(24)]
    public async Task ReleaseStations_UnsupportedDuration_Throws400(int durationHours)
    {
        await SaveAsync(TestData.BlockedStation("s-1"));

        var ex = await Assert.ThrowsAsync<ApiException>(() => _stations.ReleaseStationsAsync(new ReleaseStationsRequest
        {
            Ids = ["s-1"],
            DurationHours = durationHours
        }));

        Assert.Equal(StatusCodes.Status400BadRequest, ex.StatusCode);
        await using var db = _db.Open();
        Assert.Equal(StationStatus.Blocked, Assert.Single(await db.Stations.ToListAsync()).Status);
    }

    [Fact]
    public async Task ReleaseStations_EmptyIds_Throws400()
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() => _stations.ReleaseStationsAsync(new ReleaseStationsRequest
        {
            Ids = [],
            DurationHours = 1
        }));

        Assert.Equal(StatusCodes.Status400BadRequest, ex.StatusCode);
    }

    [Fact]
    public async Task ReleaseStations_UnknownId_Throws404()
    {
        await SaveAsync(TestData.BlockedStation("s-1"));

        var ex = await Assert.ThrowsAsync<ApiException>(() => _stations.ReleaseStationsAsync(new ReleaseStationsRequest
        {
            Ids = ["s-missing"],
            DurationHours = 1
        }));

        Assert.Equal(StatusCodes.Status404NotFound, ex.StatusCode);
    }

    [Fact]
    public async Task ReleaseStations_ReleseAlreadyReleased_ExtendsExpiry()
    {
        await SaveAsync(TestData.ReleasedStation("s-1", DateTime.UtcNow.AddHours(1)));

        var result = Assert.Single(await _stations.ReleaseStationsAsync(new ReleaseStationsRequest
        {
            Ids = ["s-1"],
            DurationHours = 10
        }));

        Assert.True(result.ReleasedUntil > DateTime.UtcNow.AddHours(9));
    }

    [Fact]
    public async Task ReleaseStations_NullOrBlankIds_Throws400()
    {
        await SaveAsync(TestData.BlockedStation("s-1"));

        var exNull = await Assert.ThrowsAsync<ApiException>(() => _stations.ReleaseStationsAsync(new ReleaseStationsRequest
        {
            Ids = [null!],
            DurationHours = 1
        }));
        Assert.Equal(StatusCodes.Status400BadRequest, exNull.StatusCode);

        var exMixed = await Assert.ThrowsAsync<ApiException>(() => _stations.ReleaseStationsAsync(new ReleaseStationsRequest
        {
            Ids = ["s-1", null!],
            DurationHours = 1
        }));
        Assert.Equal(StatusCodes.Status400BadRequest, exMixed.StatusCode);

        var exBlank = await Assert.ThrowsAsync<ApiException>(() => _stations.ReleaseStationsAsync(new ReleaseStationsRequest
        {
            Ids = ["   "],
            DurationHours = 1
        }));
        Assert.Equal(StatusCodes.Status400BadRequest, exBlank.StatusCode);
    }

    [Fact]
    public async Task ReleaseStations_ConcurrentRequests_RetainsAllReleasesAndMessages()
    {
        const int count = 30;
        var seed = Enumerable.Range(1, count)
            .Select(i => TestData.BlockedStation($"s-{i:D3}"))
            .ToArray();
        await SaveAsync(seed);

        var tasks = Enumerable.Range(1, count).Select(i =>
            _stations.ReleaseStationsAsync(new ReleaseStationsRequest
            {
                Ids = [$"s-{i:D3}"],
                DurationHours = 1
            })).ToArray();

        await Task.WhenAll(tasks);

        Assert.Empty(await _stations.GetStationsAsync("blocked"));
        Assert.Equal(count, (await _stations.GetStationsAsync("released")).Count);
        await using var db = _db.Open();
        Assert.Equal(count, await db.Messages.CountAsync());
    }

    [Fact]
    public async Task GetStationById_ExpiredRelease_ReturnsBlocked()
    {
        await SaveAsync(TestData.ReleasedStation("s-1", DateTime.UtcNow.AddMinutes(-1)));

        var station = await _stations.GetStationByIdAsync("s-1");

        Assert.Equal(StationStatus.Blocked, station.Status);
        Assert.Null(station.ReleasedUntil);
    }

    [Fact]
    public async Task UpdateStation_DoesNotChangeStatusOrExpiry()
    {
        await SaveAsync(TestData.ReleasedStation("s-1", DateTime.UtcNow.AddHours(3)));
        var before = await _stations.GetStationByIdAsync("s-1");

        var updated = await _stations.UpdateStationAsync("s-1", Fields(mac: "AA:BB:CC:DD:EE:99"));

        Assert.Equal("AA:BB:CC:DD:EE:99", updated.Mac);
        Assert.Equal(StationStatus.TemporarilyReleased, updated.Status);
        Assert.Equal(before.ReleasedUntil, updated.ReleasedUntil);
        await using var db = _db.Open();
        Assert.Equal("Station AA:BB:CC:DD:EE:99 updated", Assert.Single(await db.Messages.ToListAsync()).Text);
    }

    [Fact]
    public async Task CreateStation_StartsBlockedAndWritesBoardLine()
    {
        var created = await _stations.CreateStationAsync(new CreateStationRequest
        {
            Mac = "  AA:BB:CC:DD:EE:10  ",
            Ip = "10.9.9.9",
            SwitchDetails = "sw-new / Gi1/0/1",
            OperatingSystem = "Windows 11",
            Faculty = "Arts",
            BlockType = "Policy violation",
        });

        Assert.StartsWith("s-", created.Id, StringComparison.Ordinal);
        Assert.Equal("AA:BB:CC:DD:EE:10", created.Mac);
        Assert.Equal(StationStatus.Blocked, created.Status);
        Assert.Null(created.ReleasedUntil);
        var fetched = await _stations.GetStationByIdAsync(created.Id);
        Assert.Equal(created.Id, fetched.Id);
    }

    [Fact]
    public async Task DeleteStation_Missing_Throws404()
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() => _stations.DeleteStationAsync("s-missing"));
        Assert.Equal(StatusCodes.Status404NotFound, ex.StatusCode);
    }

    [Fact]
    public async Task UpdateStation_BlankField_Throws400()
    {
        await SaveAsync(TestData.BlockedStation("s-1"));

        var ex = await Assert.ThrowsAsync<ApiException>(() => _stations.UpdateStationAsync("s-1", Fields(ip: "  ")));
        Assert.Equal(StatusCodes.Status400BadRequest, ex.StatusCode);
    }

    [Fact]
    public async Task UpdateStation_ConcurrentWithRelease_KeepsReleaseAndEveryBoardLine()
    {
        await SaveAsync(TestData.BlockedStation("s-1"));
        var tasks = Enumerable.Range(0, 8)
            .Select(i => _stations.UpdateStationAsync("s-1", Fields(mac: $"AA:BB:CC:DD:EE:{i:D2}")))
            .Cast<Task>()
            .ToList();
        tasks.Add(_stations.ReleaseStationsAsync(new ReleaseStationsRequest
        {
            Ids = ["s-1"],
            DurationHours = 1
        }));

        await Task.WhenAll(tasks);

        var station = await _stations.GetStationByIdAsync("s-1");
        Assert.Equal(StationStatus.TemporarilyReleased, station.Status);
        Assert.NotNull(station.ReleasedUntil);
        Assert.StartsWith("AA:BB:CC:DD:EE:", station.Mac, StringComparison.Ordinal);
        await using var db = _db.Open();
        Assert.Equal(9, await db.Messages.CountAsync());
    }

    [Fact]
    public async Task UpdateStation_AfterDelete_Throws404WithoutBoardLine()
    {
        await SaveAsync(TestData.BlockedStation("s-1"));
        await _stations.DeleteStationAsync("s-1");

        var ex = await Assert.ThrowsAsync<ApiException>(() => _stations.UpdateStationAsync("s-1", Fields()));
        Assert.Equal(StatusCodes.Status404NotFound, ex.StatusCode);
        await using var db = _db.Open();
        Assert.Equal("Station 00:1A:2B:3C:4D:5E removed", Assert.Single(await db.Messages.ToListAsync()).Text);
    }

    private static UpdateStationRequest Fields(
        string mac = "AA:BB:CC:DD:EE:FF",
        string ip = "10.9.9.9") => new()
    {
        Mac = mac,
        Ip = ip,
        SwitchDetails = "sw-new / Gi1/0/1",
        OperatingSystem = "Windows 11",
        Faculty = "Arts",
        BlockType = "Policy violation",
    };

    private async Task SaveAsync(params Station[] stations)
    {
        await using var db = _db.Open();
        db.Stations.AddRange(stations);
        await db.SaveChangesAsync();
    }
}
