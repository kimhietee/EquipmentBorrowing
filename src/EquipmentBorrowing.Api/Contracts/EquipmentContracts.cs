namespace EquipmentBorrowing.Api.Contracts;

public record EquipmentDto(
    int Id,
    string EquipmentCode,
    string Name,
    string? Description,
    bool IsAvailable
);

public record RegisterEquipmentRequest(
    string? EquipmentCode,
    string? Name,
    string? Description
);

public record UpdateEquipmentRequest(
    string? EquipmentCode,
    string? Name,
    string? Description
);
