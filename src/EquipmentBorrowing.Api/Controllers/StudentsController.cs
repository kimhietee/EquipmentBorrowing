using EquipmentBorrowing.Api.Common;
using EquipmentBorrowing.Api.Contracts;
using EquipmentBorrowing.Application.Interfaces;
using EquipmentBorrowing.Application.Models;
using EquipmentBorrowing.Application.Services;
using EquipmentBorrowing.Domain;
using Microsoft.AspNetCore.Mvc;

namespace EquipmentBorrowing.Api.Controllers;

[ApiController]
[Route("api/v1/students")]
public class StudentsController : ControllerBase
{
    private readonly IStudentRepository _studentRepository;
    private readonly StudentManagementService _studentManagementService;
    private readonly BorrowingQueryService _borrowingQueryService;

    public StudentsController(
        IStudentRepository studentRepository,
        StudentManagementService studentManagementService,
        BorrowingQueryService borrowingQueryService)
    {
        _studentRepository = studentRepository;
        _studentManagementService = studentManagementService;
        _borrowingQueryService = borrowingQueryService;
    }

    // API-02: GET /api/v1/students?search=
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<StudentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetStudents([FromQuery] string? search, CancellationToken cancellationToken)
    {
        var result = await _borrowingQueryService.GetStudentsAsync(cancellationToken);
        if (!result.Success)
            return StatusCode(StatusCodes.Status500InternalServerError, new ErrorResponse("SERVER_ERROR", result.Message));

        IEnumerable<Student> students = result.Data!;
        if (!string.IsNullOrWhiteSpace(search))
        {
            var trimmed = search.Trim();
            students = students.Where(s =>
                s.Name.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                s.StudentNumber.Contains(trimmed, StringComparison.OrdinalIgnoreCase));
        }

        return Ok(students.Select(MapToDto));
    }

    // API-03: GET /api/v1/students/{id}
    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(StudentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetStudentById(int id, CancellationToken cancellationToken)
    {
        var student = await _studentRepository.GetByIdAsync(id, cancellationToken);
        if (student is null)
            return NotFound(new ErrorResponse("NOT_FOUND", $"Student with ID {id} was not found."));

        return Ok(MapToDto(student));
    }

    // API-04: POST /api/v1/students
    [HttpPost]
    [ProducesResponseType(typeof(StudentDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RegisterStudent([FromBody] RegisterStudentRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.StudentNumber))
            return BadRequest(new ErrorResponse("VALIDATION_FAILED", "Institutional student number is required."));
        if (string.IsNullOrWhiteSpace(request.FullName))
            return BadRequest(new ErrorResponse("VALIDATION_FAILED", "Student full name is required."));

        var result = await _studentManagementService.RegisterStudentAsync(
            request.StudentNumber,
            request.FullName,
            request.Contact,
            cancellationToken);

        if (!result.Success)
        {
            if (result.Status == OperationStatus.ValidationFailed)
            {
                if (result.Message.Contains("already registered", StringComparison.OrdinalIgnoreCase))
                    return Conflict(new ErrorResponse("DUPLICATE_STUDENT_NUMBER", result.Message));
                return BadRequest(new ErrorResponse("VALIDATION_FAILED", result.Message));
            }
            if (result.Status == OperationStatus.ConflictOrMissing)
                return Conflict(new ErrorResponse("CONFLICT", result.Message));

            return StatusCode(StatusCodes.Status500InternalServerError, new ErrorResponse("SERVER_ERROR", result.Message));
        }

        var dto = MapToDto(result.Data!);
        return Created($"/api/v1/students/{dto.Id}", dto);
    }

    // API-05: PUT /api/v1/students/{id}
    [HttpPut("{id:int}")]
    [ProducesResponseType(typeof(StudentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateStudent(int id, [FromBody] UpdateStudentRequest request, CancellationToken cancellationToken)
    {
        var existing = await _studentRepository.GetByIdAsync(id, cancellationToken);
        if (existing is null)
            return NotFound(new ErrorResponse("NOT_FOUND", $"Student with ID {id} was not found."));

        var studentNumber = !string.IsNullOrWhiteSpace(request.StudentNumber) ? request.StudentNumber : existing.StudentNumber;

        if (string.IsNullOrWhiteSpace(request.FullName))
            return BadRequest(new ErrorResponse("VALIDATION_FAILED", "Student full name is required."));

        var result = await _studentManagementService.UpdateStudentAsync(
            id,
            studentNumber,
            request.FullName,
            request.Contact,
            cancellationToken);

        if (!result.Success)
        {
            if (result.Status == OperationStatus.ValidationFailed)
            {
                if (result.Message.Contains("already assigned", StringComparison.OrdinalIgnoreCase))
                    return Conflict(new ErrorResponse("DUPLICATE_STUDENT_NUMBER", result.Message));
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

    // API-06: PATCH /api/v1/students/{id}/eligibility
    [HttpPatch("{id:int}/eligibility")]
    [ProducesResponseType(typeof(StudentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateStudentEligibility(int id, [FromBody] UpdateEligibilityRequest request, CancellationToken cancellationToken)
    {
        if (!request.IsEligible.HasValue)
            return BadRequest(new ErrorResponse("VALIDATION_FAILED", "Field 'isEligible' is required and must be a boolean."));

        var existing = await _studentRepository.GetByIdAsync(id, cancellationToken);
        if (existing is null)
            return NotFound(new ErrorResponse("NOT_FOUND", $"Student with ID {id} was not found."));

        var result = await _studentManagementService.SetBorrowingEligibilityAsync(id, request.IsEligible.Value, cancellationToken);
        if (!result.Success)
        {
            if (result.Status == OperationStatus.ConflictOrMissing)
                return NotFound(new ErrorResponse("NOT_FOUND", result.Message));
            return StatusCode(StatusCodes.Status500InternalServerError, new ErrorResponse("SERVER_ERROR", result.Message));
        }

        return Ok(MapToDto(result.Data!));
    }

    // API-15: GET /api/v1/students/{id}/borrowings
    [HttpGet("{id:int}/borrowings")]
    [ProducesResponseType(typeof(IEnumerable<BorrowingDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetStudentBorrowingHistory(int id, CancellationToken cancellationToken)
    {
        var student = await _studentRepository.GetByIdAsync(id, cancellationToken);
        if (student is null)
            return NotFound(new ErrorResponse("NOT_FOUND", $"Student with ID {id} was not found."));

        var result = await _borrowingQueryService.GetStudentHistoryAsync(id, cancellationToken);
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

    private static StudentDto MapToDto(Student s) =>
        new(s.Id, s.StudentNumber, s.Name, s.Contact, s.IsAllowedToBorrow);
}
