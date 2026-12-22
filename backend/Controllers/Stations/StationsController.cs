using Dashop.Api.Dtos.Common;
using Dashop.Api.Dtos.Stations;
using Dashop.Api.Services.Stations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Dashop.Api.Controllers.Stations;

[ApiController]
[Authorize]
[Route("api/stations")]
public class StationsController : ControllerBase
{
    private readonly StationsService _stations;

    public StationsController(StationsService stations)
    {
        _stations = stations;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<StationResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IEnumerable<StationResponse>>> GetStations([FromQuery] string? status)
    {
        return Ok(await _stations.GetStationsAsync(status));
    }

    [HttpGet("{id}")]
    [ProducesResponseType(typeof(StationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<StationResponse>> GetStation(string id)
    {
        return Ok(await _stations.GetStationByIdAsync(id));
    }

    [HttpPost]
    [Authorize(Roles = "Admin")]
    [ProducesResponseType(typeof(StationResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<StationResponse>> CreateStation([FromBody] CreateStationRequest request)
    {
        var created = await _stations.CreateStationAsync(request);
        return Created($"/api/stations/{created.Id}", created);
    }

    [HttpPut("{id}")]
    [Authorize(Roles = "Admin")]
    [ProducesResponseType(typeof(StationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<StationResponse>> UpdateStation(string id, [FromBody] UpdateStationRequest request)
    {
        return Ok(await _stations.UpdateStationAsync(id, request));
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = "Admin")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteStation(string id)
    {
        await _stations.DeleteStationAsync(id);
        return NoContent();
    }

    [HttpPost("release")]
    [Authorize(Roles = "Admin,Operator")]
    [ProducesResponseType(typeof(IEnumerable<StationResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IEnumerable<StationResponse>>> ReleaseStations([FromBody] ReleaseStationsRequest request)
    {
        return Ok(await _stations.ReleaseStationsAsync(request));
    }
}
