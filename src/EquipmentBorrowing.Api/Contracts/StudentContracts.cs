namespace EquipmentBorrowing.Api.Contracts;

public record StudentDto(
    int Id,
    string StudentNumber,
    string FullName,
    string? Contact,
    bool IsEligible
);

public record RegisterStudentRequest(
    string? StudentNumber,
    string? FullName,
    string? Contact
);

public record UpdateStudentRequest(
    string? StudentNumber,
    string? FullName,
    string? Contact
);

public record UpdateEligibilityRequest(
    bool? IsEligible
);
