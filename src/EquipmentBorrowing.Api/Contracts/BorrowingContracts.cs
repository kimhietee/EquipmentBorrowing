namespace EquipmentBorrowing.Api.Contracts;

public record BorrowingDto(
    int Id,
    int StudentId,
    int EquipmentId,
    string BorrowedDate,
    string ExpectedReturnDate,
    string? ReturnedDate,
    string Status,
    string? StudentNumber = null,
    string? StudentName = null,
    string? EquipmentCode = null,
    string? EquipmentName = null
);

public record CreateBorrowingRequest(
    int? StudentId,
    int? EquipmentId,
    string? ExpectedReturnDate
);

public record CheckoutRequest(
    int? StudentId,
    List<int>? EquipmentIds,
    string? ExpectedReturnDate
);

public record CheckoutResponse(
    IReadOnlyList<BorrowingDto> Borrowings
);
