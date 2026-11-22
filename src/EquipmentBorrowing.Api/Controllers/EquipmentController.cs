using System.Text.Json;
using EquipmentBorrowing.Api.Common;
using EquipmentBorrowing.Api.Contracts;
using EquipmentBorrowing.Application.Interfaces;
using EquipmentBorrowing.Application.Models;
using EquipmentBorrowing.Application.Services;
using EquipmentBorrowing.Domain;
using Microsoft.AspNetCore.Mvc;

namespace EquipmentBorrowing.Api.Controllers;

[ApiController]
[Route("api/v1/equipment")]
public class EquipmentController : ControllerBase
{
    private readonly IEquipmentRepository _equipmentRepository;
    private readonly EquipmentManagementService _equipmentManagementService;
    private readonly BorrowingQueryService _borrowingQueryService;

    public EquipmentController(
        IEquipmentRepository equipmentRepository,
        EquipmentManagementService equipmentManagementService,
        BorrowingQueryService borrowingQueryService)
    {
        _equipmentRepository = equipmentRepository;
        _equipmentManagementService = equipmentManagementService;
        _borrowingQueryService = borrowingQueryService;
    }

    // API-01: GET /api/v1/equipment?available=true
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<EquipmentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetEquipment([FromQuery] string? available, CancellationToken cancellationToken)
    {
        bool? filterAvailable = null;
        if (!string.IsNullOrWhiteSpace(available))
        {
            if (bool.TryParse(available, out var parsed))
            {
                filterAvailable = parsed;
            }
            else
            {
                return BadRequest(new ErrorResponse("VALIDATION_FAILED", "Malformed boolean parameter 'available'. Expected 'true' or 'false'."));
            }
        }

        var result = await _borrowingQueryService.GetEquipmentCatalogAsync(filterAvailable == true, cancellationToken);
        if (!result.Success)
            return StatusCode(StatusCodes.Status500InternalServerError, new ErrorResponse("SERVER_ERROR", result.Message));

        var list = result.Data!.Select(MapToDto);
        return Ok(list);
    }

    // API-07: GET /api/v1/equipment/{id}
    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(EquipmentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetEquipmentById(int id, CancellationToken cancellationToken)
    {
        var item = await _equipmentRepository.GetByIdAsync(id, cancellationToken);
        if (item is null)
            return NotFound(new ErrorResponse("NOT_FOUND", $"Equipment with ID {id} was not found."));

        return Ok(MapToDto(item));
    }

    // API-08: POST /api/v1/equipment
    [HttpPost]
    [ProducesResponseType(typeof(EquipmentDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RegisterEquipment([FromBody] RegisterEquipmentRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.EquipmentCode))
            return BadRequest(new ErrorResponse("VALIDATION_FAILED", "Equipment code is required."));
        if (string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(new ErrorResponse("VALIDATION_FAILED", "Equipment name is required."));

        var result = await _equipmentManagementService.RegisterEquipmentAsync(
            request.EquipmentCode,
            request.Name,
            request.Description,
            cancellationToken);

        if (!result.Success)
        {
            if (result.Status == OperationStatus.ValidationFailed)
            {
                if (result.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase))
                    return Conflict(new ErrorResponse("DUPLICATE_EQUIPMENT_CODE", result.Message));
                return BadRequest(new ErrorResponse("VALIDATION_FAILED", result.Message));
            }
            if (result.Status == OperationStatus.ConflictOrMissing)
                return Conflict(new ErrorResponse("CONFLICT", result.Message));

            return StatusCode(StatusCodes.Status500InternalServerError, new ErrorResponse("SERVER_ERROR", result.Message));
        }

        var dto = MapToDto(result.Data!);
        return Created($"/api/v1/equipment/{dto.Id}", dto);
    }

    // API-09: PUT /api/v1/equipment/{id}
    [HttpPut("{id:int}")]
    [ProducesResponseType(typeof(EquipmentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateEquipment(int id, [FromBody] JsonElement rawBody, CancellationToken cancellationToken)
    {
        // Rejection of protected fields like isAvailable or availability
        if (rawBody.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in rawBody.EnumerateObject())
            {
                if (prop.NameEquals("isAvailable") || prop.NameEquals("available") || prop.NameEquals("status") || prop.NameEquals("id"))
                {
                    return BadRequest(new ErrorResponse("PROTECTED_FIELD_MODIFICATION", $"Field '{prop.Name}' is protected and cannot be edited as descriptive data."));
                }
            }
        }

        string? equipmentCode = rawBody.TryGetProperty("equipmentCode", out var pCode) && pCode.ValueKind == JsonValueKind.String ? pCode.GetString() : null;
        string? name = rawBody.TryGetProperty("name", out var pName) && pName.ValueKind == JsonValueKind.String ? pName.GetString() : null;
        string? description = null;
        if (rawBody.TryGetProperty("description", out var pDesc))
        {
            if (pDesc.ValueKind == JsonValueKind.String)
                description = pDesc.GetString();
            else if (pDesc.ValueKind != JsonValueKind.Null)
                return BadRequest(new ErrorResponse("VALIDATION_FAILED", "Description must be a string or null."));
        }

        var existing = await _equipmentRepository.GetByIdAsync(id, cancellationToken);
        if (existing is null)
            return NotFound(new ErrorResponse("NOT_FOUND", $"Equipment with ID {id} was not found."));

        var effectiveCode = !string.IsNullOrWhiteSpace(equipmentCode) ? equipmentCode : existing.Identifier;

        if (string.IsNullOrWhiteSpace(name))
            return BadRequest(new ErrorResponse("VALIDATION_FAILED", "Equipment name is required."));

        var result = await _equipmentManagementService.UpdateEquipmentAsync(
            id,
            effectiveCode,
            name,
            description,
            cancellationToken);

        if (!result.Success)
        {
            if (result.Status == OperationStatus.ValidationFailed)
            {
                if (result.Message.Contains("already assigned", StringComparison.OrdinalIgnoreCase))
                    return Conflict(new ErrorResponse("DUPLICATE_IDENTIFIER", result.Message));
                return BadRequest(new ErrorResponse("VALIDATION_FAILED", result.Message));
            }
            if (result.Status == OperationStatus.ConflictOrMissing)
            {
                if (result.Message.Contains("no longer exists", StringComparison.OrdinalIgnoreCase))
                    return NotFound(new ErrorResponse("NOT_FOUND", result.Message));
                return Conflict(new ErrorResponse("CONFLICT", result.Message));
            }

            return StatusCode(StatusCodes.Status500InternalServerError, new ErrorResponse("SERVER_ERROR", result.Message));
        }

        return Ok(MapToDto(result.Data!));
    }

    // API-16: GET /api/v1/equipment/{id}/borrowings
    [HttpGet("{id:int}/borrowings")]
    [ProducesResponseType(typeof(IEnumerable<BorrowingDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetEquipmentBorrowingHistory(int id, CancellationToken cancellationToken)
    {
        var equipment = await _equipmentRepository.GetByIdAsync(id, cancellationToken);
        if (equipment is null)
            return NotFound(new ErrorResponse("NOT_FOUND", $"Equipment with ID {id} was not found."));

        var result = await _borrowingQueryService.GetEquipmentHistoryAsync(id, cancellationToken);
        if (!result.Success)
        {
            if (result.Status == OperationStatus.ConflictOrMissing)
                return NotFound(new ErrorResponse("NOT_FOUND", result.Message));
            return StatusCode(StatusCodes.Status500InternalServerError, new ErrorResponse("SERVER_ERROR", result.Message));
        }

        var list = result.Data!.Select(r => new BorrowingDto(
            r.BorrowingId,
            r.StudentId,
            r.EquipmentId,
            r.DateBorrowed.ToString("yyyy-MM-dd"),
            r.ExpectedReturnDate.ToString("yyyy-MM-dd"),
            r.ReturnedAt?.ToString("yyyy-MM-dd"),
            r.Status.ToString(),
            r.StudentNumber,
            r.StudentName,
            r.EquipmentIdentifier,
            r.EquipmentName
        ));

        return Ok(list);
    }

    private static EquipmentDto MapToDto(Equipment e) =>
        new(e.Id, e.Identifier, e.Name, e.Description, e.IsAvailable);
}
