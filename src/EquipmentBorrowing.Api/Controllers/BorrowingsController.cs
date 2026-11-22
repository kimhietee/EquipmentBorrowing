using System.Globalization;
using EquipmentBorrowing.Api.Common;
using EquipmentBorrowing.Api.Contracts;
using EquipmentBorrowing.Application.Interfaces;
using EquipmentBorrowing.Application.Models;
using EquipmentBorrowing.Application.Services;
using Microsoft.AspNetCore.Mvc;

namespace EquipmentBorrowing.Api.Controllers;

[ApiController]
[Route("api/v1/borrowings")]
public class BorrowingsController : ControllerBase
{
    private readonly IBorrowingRepository _borrowingRepository;
    private readonly IStudentRepository _studentRepository;
    private readonly IEquipmentRepository _equipmentRepository;
    private readonly BorrowEquipmentService _borrowEquipmentService;
    private readonly ReturnEquipmentService _returnEquipmentService;
    private readonly BorrowingQueryService _borrowingQueryService;
    private readonly ISystemClock _clock;

    public BorrowingsController(
        IBorrowingRepository borrowingRepository,
        IStudentRepository studentRepository,
        IEquipmentRepository equipmentRepository,
        BorrowEquipmentService borrowEquipmentService,
        ReturnEquipmentService returnEquipmentService,
        BorrowingQueryService borrowingQueryService,
        ISystemClock clock)
    {
        _borrowingRepository = borrowingRepository;
        _studentRepository = studentRepository;
        _equipmentRepository = equipmentRepository;
        _borrowEquipmentService = borrowEquipmentService;
        _returnEquipmentService = returnEquipmentService;
        _borrowingQueryService = borrowingQueryService;
        _clock = clock;
    }

    // API-10: POST /api/v1/borrowings
    [HttpPost]
    [ProducesResponseType(typeof(BorrowingDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateBorrowing([FromBody] CreateBorrowingRequest request, CancellationToken cancellationToken)
    {
        if (!request.StudentId.HasValue || request.StudentId.Value <= 0)
            return BadRequest(new ErrorResponse("VALIDATION_FAILED", "Field 'studentId' is required and must be greater than zero."));

        if (!request.EquipmentId.HasValue || request.EquipmentId.Value <= 0)
            return BadRequest(new ErrorResponse("VALIDATION_FAILED", "Field 'equipmentId' is required and must be greater than zero."));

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

        // Verify references exist before calling business service to return exact 404 if missing
        var student = await _studentRepository.GetByIdAsync(request.StudentId.Value, cancellationToken);
        if (student is null)
            return NotFound(new ErrorResponse("NOT_FOUND", $"Student with ID {request.StudentId.Value} was not found."));

        var equipment = await _equipmentRepository.GetByIdAsync(request.EquipmentId.Value, cancellationToken);
        if (equipment is null)
            return NotFound(new ErrorResponse("NOT_FOUND", $"Equipment with ID {request.EquipmentId.Value} was not found."));

        var result = await _borrowEquipmentService.BorrowAsync(
            request.StudentId.Value,
            request.EquipmentId.Value,
            expectedDate,
            cancellationToken);

        if (!result.Success)
        {
            if (result.Status == OperationStatus.ValidationFailed)
            {
                // Ineligible student, max limit, etc.
                return Conflict(new ErrorResponse("CONFLICT", result.Message));
            }
            if (result.Status == OperationStatus.ConflictOrMissing)
            {
                return Conflict(new ErrorResponse("CONFLICT", result.Message));
            }

            return StatusCode(StatusCodes.Status500InternalServerError, new ErrorResponse("SERVER_ERROR", result.Message));
        }

        var dto = new BorrowingDto(
            result.Borrowing!.Id,
            result.Borrowing.StudentId,
            result.Borrowing.EquipmentId,
            result.Borrowing.DateBorrowed.ToString("yyyy-MM-dd"),
            result.Borrowing.ExpectedReturnDate.ToString("yyyy-MM-dd"),
            result.Borrowing.ReturnedAt?.ToString("yyyy-MM-dd"),
            result.Borrowing.Status.ToString(),
            student.StudentNumber,
            student.Name,
            equipment.Identifier,
            equipment.Name
        );

        return Created($"/api/v1/borrowings/{dto.Id}", dto);
    }

    // API-12: POST /api/v1/borrowings/{id}/return
    [HttpPost("{id:int}/return")]
    [HttpPut("{id:int}/return")]
    [ProducesResponseType(typeof(BorrowingDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ReturnBorrowing(int id, CancellationToken cancellationToken)
    {
        var existing = await _borrowingRepository.GetByIdAsync(id, cancellationToken);
        if (existing is null)
            return NotFound(new ErrorResponse("NOT_FOUND", $"Borrowing record with ID {id} was not found."));

        if (existing.Status == Domain.BorrowingStatus.Returned)
            return Conflict(new ErrorResponse("ALREADY_RETURNED", "This borrowing has already been returned."));

        var result = await _returnEquipmentService.ReturnAsync(id, cancellationToken);
        if (!result.Success)
        {
            if (result.Status == OperationStatus.ConflictOrMissing)
                return NotFound(new ErrorResponse("NOT_FOUND", result.Message));
            if (result.Status == OperationStatus.ValidationFailed)
                return Conflict(new ErrorResponse("CONFLICT", result.Message));

            return StatusCode(StatusCodes.Status500InternalServerError, new ErrorResponse("SERVER_ERROR", result.Message));
        }

        var student = await _studentRepository.GetByIdAsync(result.Borrowing!.StudentId, cancellationToken);
        var equipment = await _equipmentRepository.GetByIdAsync(result.Borrowing.EquipmentId, cancellationToken);

        var dto = new BorrowingDto(
            result.Borrowing.Id,
            result.Borrowing.StudentId,
            result.Borrowing.EquipmentId,
            result.Borrowing.DateBorrowed.ToString("yyyy-MM-dd"),
            result.Borrowing.ExpectedReturnDate.ToString("yyyy-MM-dd"),
            result.Borrowing.ReturnedAt?.ToString("yyyy-MM-dd"),
            result.Borrowing.Status.ToString(),
            student?.StudentNumber,
            student?.Name,
            equipment?.Identifier,
            equipment?.Name
        );

        return Ok(dto);
    }

    // API-13: GET /api/v1/borrowings/{id}
    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(BorrowingDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetBorrowingById(int id, CancellationToken cancellationToken)
    {
        var borrowing = await _borrowingRepository.GetByIdAsync(id, cancellationToken);
        if (borrowing is null)
            return NotFound(new ErrorResponse("NOT_FOUND", $"Borrowing record with ID {id} was not found."));

        var student = await _studentRepository.GetByIdAsync(borrowing.StudentId, cancellationToken);
        var equipment = await _equipmentRepository.GetByIdAsync(borrowing.EquipmentId, cancellationToken);

        var dto = new BorrowingDto(
            borrowing.Id,
            borrowing.StudentId,
            borrowing.EquipmentId,
            borrowing.DateBorrowed.ToString("yyyy-MM-dd"),
            borrowing.ExpectedReturnDate.ToString("yyyy-MM-dd"),
            borrowing.ReturnedAt?.ToString("yyyy-MM-dd"),
            borrowing.Status.ToString(),
            student?.StudentNumber,
            student?.Name,
            equipment?.Identifier,
            equipment?.Name
        );

        return Ok(dto);
    }

    // API-14: GET /api/v1/borrowings?search=&status=Active|Returned|All&sort=borrowedDate|expectedReturnDate&direction=asc|desc
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<BorrowingDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SearchBorrowings(
        [FromQuery] string? search,
        [FromQuery] string? q = null,
        [FromQuery] string? status = "All",
        [FromQuery] string? sort = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? direction = null,
        [FromQuery] string? sortDirection = null,
        CancellationToken cancellationToken = default)
    {
        var effectiveSearch = !string.IsNullOrWhiteSpace(q) ? q : search;
        var effectiveSort = !string.IsNullOrWhiteSpace(sortBy) ? sortBy : (!string.IsNullOrWhiteSpace(sort) ? sort : "borrowedDate");
        var effectiveDirection = !string.IsNullOrWhiteSpace(sortDirection) ? sortDirection : (!string.IsNullOrWhiteSpace(direction) ? direction : "asc");

        BorrowingStatusFilter statusFilter;
        if (string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase))
            statusFilter = BorrowingStatusFilter.Active;
        else if (string.Equals(status, "Returned", StringComparison.OrdinalIgnoreCase))
            statusFilter = BorrowingStatusFilter.Returned;
        else if (string.IsNullOrWhiteSpace(status) || string.Equals(status, "All", StringComparison.OrdinalIgnoreCase))
            statusFilter = BorrowingStatusFilter.All;
        else
            return BadRequest(new ErrorResponse("VALIDATION_FAILED", $"Invalid status '{status}'. Expected 'Active', 'Returned', or 'All'."));

        BorrowingSortField domainSortField = BorrowingSortField.DateBorrowed;
        bool isCustomInMemorySort = false;

        if (string.Equals(effectiveSort, "borrowedDate", StringComparison.OrdinalIgnoreCase) || string.Equals(effectiveSort, "dateBorrowed", StringComparison.OrdinalIgnoreCase))
            domainSortField = BorrowingSortField.DateBorrowed;
        else if (string.Equals(effectiveSort, "expectedReturnDate", StringComparison.OrdinalIgnoreCase))
            domainSortField = BorrowingSortField.ExpectedReturnDate;
        else if (string.Equals(effectiveSort, "studentName", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(effectiveSort, "equipmentName", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(effectiveSort, "status", StringComparison.OrdinalIgnoreCase))
        {
            isCustomInMemorySort = true;
        }
        else
            return BadRequest(new ErrorResponse("VALIDATION_FAILED", $"Invalid sort field '{effectiveSort}'. Expected 'borrowedDate', 'expectedReturnDate', 'studentName', 'equipmentName', or 'status'."));

        SortDirection domainSortDirection;
        if (string.Equals(effectiveDirection, "asc", StringComparison.OrdinalIgnoreCase))
            domainSortDirection = SortDirection.Ascending;
        else if (string.Equals(effectiveDirection, "desc", StringComparison.OrdinalIgnoreCase))
            domainSortDirection = SortDirection.Descending;
        else
            return BadRequest(new ErrorResponse("VALIDATION_FAILED", $"Invalid direction '{effectiveDirection}'. Expected 'asc' or 'desc'."));

        var query = new BorrowingSearchQuery(effectiveSearch, statusFilter, domainSortField, domainSortDirection);
        var result = await _borrowingQueryService.SearchBorrowingsAsync(query, cancellationToken);
        if (!result.Success)
            return StatusCode(StatusCodes.Status500InternalServerError, new ErrorResponse("SERVER_ERROR", result.Message));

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
        )).ToList();

        if (isCustomInMemorySort)
        {
            bool isDesc = domainSortDirection == SortDirection.Descending;
            if (string.Equals(effectiveSort, "studentName", StringComparison.OrdinalIgnoreCase))
            {
                list = isDesc ? list.OrderByDescending(x => x.StudentName).ThenBy(x => x.Id).ToList()
                              : list.OrderBy(x => x.StudentName).ThenBy(x => x.Id).ToList();
            }
            else if (string.Equals(effectiveSort, "equipmentName", StringComparison.OrdinalIgnoreCase))
            {
                list = isDesc ? list.OrderByDescending(x => x.EquipmentName).ThenBy(x => x.Id).ToList()
                              : list.OrderBy(x => x.EquipmentName).ThenBy(x => x.Id).ToList();
            }
            else if (string.Equals(effectiveSort, "status", StringComparison.OrdinalIgnoreCase))
            {
                list = isDesc ? list.OrderByDescending(x => x.Status).ThenBy(x => x.Id).ToList()
                              : list.OrderBy(x => x.Status).ThenBy(x => x.Id).ToList();
            }
        }

        return Ok(list);
    }
}
