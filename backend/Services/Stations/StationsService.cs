using Dashop.Api.Dtos.Stations;
using Dashop.Api.Exceptions;
using Dashop.Api.Models;
using Dashop.Api.Persistence;
using Dashop.Api.Services.Messages;
using Microsoft.EntityFrameworkCore;

namespace Dashop.Api.Services.Stations;

public class StationsService(IDbContextFactory<DashopDbContext> contexts)
{
    private static readonly HashSet<int> AllowedDurations = [1, 10];

    public async Task<IReadOnlyList<StationResponse>> GetStationsAsync(
        string? status,
        CancellationToken cancellationToken = default)
    {
        var filter = NormalizeStatusFilter(status);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var stations = await db.Stations.ToListAsync(cancellationToken);
        if (ApplyExpiryCorrections(stations))
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return stations
            .Where(station => station.Status == filter)
            .Select(ToResponse)
            .ToList();
    }

    public async Task<IReadOnlyList<StationResponse>> ReleaseStationsAsync(
        ReleaseStationsRequest request,
        CancellationToken cancellationToken = default)
    {
        var ids = NormalizeIds(request.Ids);
        if (!AllowedDurations.Contains(request.DurationHours))
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Duration must be 1 or 10 hours.");
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var stations = await db.Stations.ToListAsync(cancellationToken);
        ApplyExpiryCorrections(stations);

        var selected = new List<Station>();
        foreach (var id in ids)
        {
            var station = stations.FirstOrDefault(candidate => candidate.Id == id)
                ?? throw new ApiException(StatusCodes.Status404NotFound, $"Station '{id}' was not found.");
            selected.Add(station);
        }

        var releasedUntil = UtcClock.Now().AddHours(request.DurationHours);
        foreach (var station in selected)
        {
            station.Status = StationStatus.TemporarilyReleased;
            station.ReleasedUntil = releasedUntil;
        }

        var label = selected.Count == 1 ? "1 Station released" : $"{selected.Count} Stations released";
        MessagesService.Add(db, label);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return selected.Select(ToResponse).ToList();
    }

    public async Task<StationResponse> GetStationByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var station = await db.Stations.FirstOrDefaultAsync(candidate => candidate.Id == id, cancellationToken)
            ?? throw new ApiException(StatusCodes.Status404NotFound, "Station not found.");
        if (ApplyExpiryCorrections([station]))
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return ToResponse(station);
    }

    public async Task<StationResponse> CreateStationAsync(
        CreateStationRequest request,
        CancellationToken cancellationToken = default)
    {
        var fields = NormalizeFields(
            request.Mac,
            request.Ip,
            request.SwitchDetails,
            request.OperatingSystem,
            request.Faculty,
            request.BlockType);

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var station = new Station
        {
            Id = $"s-{Guid.NewGuid():N}"[..14],
            Mac = fields.Mac,
            Ip = fields.Ip,
            SwitchDetails = fields.SwitchDetails,
            OperatingSystem = fields.OperatingSystem,
            Faculty = fields.Faculty,
            BlockType = fields.BlockType,
            Status = StationStatus.Blocked,
            ReleasedUntil = null,
        };
        db.Stations.Add(station);
        MessagesService.Add(db, $"Station {station.Mac} created");
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ToResponse(station);
    }

    public async Task<StationResponse> UpdateStationAsync(
        string id,
        UpdateStationRequest request,
        CancellationToken cancellationToken = default)
    {
        var fields = NormalizeFields(
            request.Mac,
            request.Ip,
            request.SwitchDetails,
            request.OperatingSystem,
            request.Faculty,
            request.BlockType);

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var affected = await db.Stations
            .Where(station => station.Id == id)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(station => station.Mac, fields.Mac)
                    .SetProperty(station => station.Ip, fields.Ip)
                    .SetProperty(station => station.SwitchDetails, fields.SwitchDetails)
                    .SetProperty(station => station.OperatingSystem, fields.OperatingSystem)
                    .SetProperty(station => station.Faculty, fields.Faculty)
                    .SetProperty(station => station.BlockType, fields.BlockType),
                cancellationToken);
        if (affected == 0)
        {
            throw new ApiException(StatusCodes.Status404NotFound, "Station not found.");
        }

        MessagesService.Add(db, $"Station {fields.Mac} updated");
        await db.SaveChangesAsync(cancellationToken);
        var station = await db.Stations.AsNoTracking().SingleAsync(candidate => candidate.Id == id, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ToResponse(station);
    }

    public async Task DeleteStationAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var mac = await db.Stations
            .Where(station => station.Id == id)
            .Select(station => station.Mac)
            .FirstOrDefaultAsync(cancellationToken);
        if (mac is null)
        {
            throw new ApiException(StatusCodes.Status404NotFound, "Station not found.");
        }

        var affected = await db.Stations
            .Where(station => station.Id == id)
            .ExecuteDeleteAsync(cancellationToken);
        if (affected == 0)
        {
            throw new ApiException(StatusCodes.Status404NotFound, "Station not found.");
        }

        MessagesService.Add(db, $"Station {mac} removed");
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static StationFields NormalizeFields(
        string mac,
        string ip,
        string switchDetails,
        string operatingSystem,
        string faculty,
        string blockType)
    {
        var fields = new StationFields(
            Require(mac, "Mac", 64),
            Require(ip, "Ip", 64),
            Require(switchDetails, "Switch details", 256),
            Require(operatingSystem, "Operating system", 128),
            Require(faculty, "Faculty", 128),
            Require(blockType, "Block type", 128));
        return fields;
    }

    private static string Require(string? value, string label, int maxLength)
    {
        var trimmed = (value ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, $"{label} is required.");
        }

        if (trimmed.Length > maxLength)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, $"{label} must be at most {maxLength} characters.");
        }

        return trimmed;
    }

    private readonly record struct StationFields(
        string Mac,
        string Ip,
        string SwitchDetails,
        string OperatingSystem,
        string Faculty,
        string BlockType);

    private static bool ApplyExpiryCorrections(List<Station> stations)
    {
        var now = DateTime.UtcNow;
        var changed = false;
        foreach (var station in stations)
        {
            if (station.Status != StationStatus.TemporarilyReleased || station.ReleasedUntil is null)
            {
                continue;
            }

            var until = station.ReleasedUntil.Value.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(station.ReleasedUntil.Value, DateTimeKind.Utc)
                : station.ReleasedUntil.Value.ToUniversalTime();
            if (until > now)
            {
                continue;
            }

            station.Status = StationStatus.Blocked;
            station.ReleasedUntil = null;
            changed = true;
        }

        return changed;
    }

    private static string NormalizeStatusFilter(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Query parameter 'status' is required (blocked or released).");
        }

        return status.Trim().ToLowerInvariant() switch
        {
            "blocked" => StationStatus.Blocked,
            "released" => StationStatus.TemporarilyReleased,
            _ => throw new ApiException(StatusCodes.Status400BadRequest, "Query parameter 'status' must be 'blocked' or 'released'.")
        };
    }

    private static List<string> NormalizeIds(IEnumerable<string?>? ids)
    {
        if (ids is null)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "At least one station id is required.");
        }

        var normalized = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rawId in ids)
        {
            if (string.IsNullOrWhiteSpace(rawId))
            {
                throw new ApiException(StatusCodes.Status400BadRequest, "Station ids must be non-empty strings.");
            }

            var trimmed = rawId.Trim();
            if (seen.Add(trimmed))
            {
                normalized.Add(trimmed);
            }
        }

        if (normalized.Count == 0)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "At least one station id is required.");
        }

        return normalized;
    }

    private static StationResponse ToResponse(Station station) => new()
    {
        Id = station.Id,
        Mac = station.Mac,
        Ip = station.Ip,
        SwitchDetails = station.SwitchDetails,
        OperatingSystem = station.OperatingSystem,
        Faculty = station.Faculty,
        BlockType = station.BlockType,
        Status = station.Status,
        ReleasedUntil = station.ReleasedUntil,
    };
}
