using System.Globalization;
using EquipmentBorrowing.Api.Common;
using EquipmentBorrowing.Api.Contracts;
using EquipmentBorrowing.Application.Interfaces;
using EquipmentBorrowing.Application.Models;
using EquipmentBorrowing.Application.Services;
using Microsoft.AspNetCore.Mvc;

namespace EquipmentBorrowing.Api.Controllers;

[ApiController]
[Route("api/v1/checkout-requests")]
public class CheckoutRequestsController : ControllerBase
{
    private readonly IStudentRepository _studentRepository;
    private readonly IEquipmentRepository _equipmentRepository;
    private readonly BorrowEquipmentService _borrowEquipmentService;
    private readonly ISystemClock _clock;

    public CheckoutRequestsController(
        IStudentRepository studentRepository,
        IEquipmentRepository equipmentRepository,
        BorrowEquipmentService borrowEquipmentService,
        ISystemClock clock)
    {
        _studentRepository = studentRepository;
        _equipmentRepository = equipmentRepository;
        _borrowEquipmentService = borrowEquipmentService;
        _clock = clock;
    }

    // API-11: POST /api/v1/checkout-requests
    [HttpPost]
    [ProducesResponseType(typeof(CheckoutResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Checkout([FromBody] CheckoutRequest request, CancellationToken cancellationToken)
    {
        if (!request.StudentId.HasValue || request.StudentId.Value <= 0)
            return BadRequest(new ErrorResponse("VALIDATION_FAILED", "Field 'studentId' is required and must be greater than zero."));

        if (request.EquipmentIds is null || request.EquipmentIds.Count < 2)
            return BadRequest(new ErrorResponse("VALIDATION_FAILED", "Multi-item checkout requires at least two equipment items."));

        if (request.EquipmentIds.Any(id => id <= 0))
            return BadRequest(new ErrorResponse("VALIDATION_FAILED", "All equipment IDs must be valid positive integers."));

        if (request.EquipmentIds.Distinct().Count() != request.EquipmentIds.Count)
            return BadRequest(new ErrorResponse("VALIDATION_FAILED", "Duplicate equipment items are not allowed in a multi-item checkout."));

        if (string.IsNullOrWhiteSpace(request.ExpectedReturnDate) ||
            !DateTime.TryParseExact(request.ExpectedReturnDate.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var expectedDate))
        {
            return BadRequest(new ErrorResponse("VALIDATION_FAILED", "Expected return date is required and must follow the format 'YYYY-MM-DD'."));
        }

        var today = _clock.Today;
        if (expectedDate.Date <= today)
        {
            return BadRequest(new ErrorResponse("VALIDATION_FAILED", $"Expected return date must be later than the local checkout date ({today:yyyy-MM-dd})."));
        }

        // Verify references exist
        var student = await _studentRepository.GetByIdAsync(request.StudentId.Value, cancellationToken);
        if (student is null)
            return NotFound(new ErrorResponse("NOT_FOUND", $"Student with ID {request.StudentId.Value} was not found."));

        var items = await _equipmentRepository.GetByIdsAsync(request.EquipmentIds, cancellationToken);
        var loadedIds = items.Select(e => e.Id).ToHashSet();
        foreach (var id in request.EquipmentIds)
        {
            if (!loadedIds.Contains(id))
                return NotFound(new ErrorResponse("NOT_FOUND", $"Equipment with ID {id} was not found."));
        }

        var result = await _borrowEquipmentService.CheckoutMultipleAsync(
            request.StudentId.Value,
            request.EquipmentIds,
            expectedDate,
            cancellationToken);

        if (!result.Success)
        {
            if (result.Status == OperationStatus.ValidationFailed || result.Status == OperationStatus.ConflictOrMissing)
            {
                return Conflict(new ErrorResponse("CONFLICT", result.Message));
            }

            return StatusCode(StatusCodes.Status500InternalServerError, new ErrorResponse("SERVER_ERROR", result.Message));
        }

        var itemsById = items.ToDictionary(e => e.Id);
        var dtos = result.Data!.Select(b => new BorrowingDto(
            b.Id,
            b.StudentId,
            b.EquipmentId,
            b.DateBorrowed.ToString("yyyy-MM-dd"),
            b.ExpectedReturnDate.ToString("yyyy-MM-dd"),
            b.ReturnedAt?.ToString("yyyy-MM-dd"),
            b.Status.ToString(),
            student.StudentNumber,
            student.Name,
            itemsById.TryGetValue(b.EquipmentId, out var eq) ? eq.Identifier : null,
            itemsById.TryGetValue(b.EquipmentId, out var eq2) ? eq2.Name : null
        )).ToList();

        return Created("/api/v1/borrowings", new CheckoutResponse(dtos));
    }
}
