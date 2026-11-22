using EquipmentBorrowing.Domain;
using EquipmentBorrowing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EquipmentBorrowing.Api.Data;

public static class ControlledDatasetSeeder
{
    public static async Task ResetAndSeedAsync(EquipmentBorrowingDbContext db)
    {
        await db.Database.MigrateAsync();

        // Remove existing data in reverse FK order
        db.Borrowings.RemoveRange(await db.Borrowings.ToListAsync());
        db.Equipment.RemoveRange(await db.Equipment.ToListAsync());
        db.Students.RemoveRange(await db.Students.ToListAsync());
        await db.SaveChangesAsync();

        var s1 = new Student(0, "ST-100", "Ada Cruz", isAllowedToBorrow: true, contact: null);
        var s2 = new Student(0, "ST-200", "Ben Diaz", isAllowedToBorrow: false, contact: null);
        var s3 = new Student(0, "ST-300", "Cara Lim", isAllowedToBorrow: true, contact: null);
        var s4 = new Student(0, "ST-400", "Dani Ong", isAllowedToBorrow: true, contact: null);

        var e1 = new Equipment(0, "EQ-001", "Camera", null, isAvailable: false);
        var e2 = new Equipment(0, "EQ-002", "Laptop", null, isAvailable: true);
        var e3 = new Equipment(0, "EQ-003", "Projector", null, isAvailable: true);
        var e4 = new Equipment(0, "EQ-004", "Tablet", null, isAvailable: false);
        var e5 = new Equipment(0, "EQ-005", "Microphone", null, isAvailable: false);
        var e6 = new Equipment(0, "EQ-006", "Tripod", null, isAvailable: true);
        var e7 = new Equipment(0, "EQ-007", "Speaker", null, isAvailable: true);

        db.Students.AddRange(s1, s2, s3, s4);
        db.Equipment.AddRange(e1, e2, e3, e4, e5, e6, e7);
        await db.SaveChangesAsync();

        // Borrowings:
        // S1 + E1: borrowed 2026-11-01, expected 2026-11-09 (Active)
        var b1 = new Borrowing(
            0,
            s1.Id,
            e1.Id,
            DateTime.SpecifyKind(new DateTime(2026, 11, 1), DateTimeKind.Unspecified),
            DateTime.SpecifyKind(new DateTime(2026, 11, 9), DateTimeKind.Unspecified));

        // S1 + E3: borrowed 2026-11-02, expected 2026-11-12, returned 2026-11-08 (Returned)
        var b3 = new Borrowing(
            0,
            s1.Id,
            e3.Id,
            DateTime.SpecifyKind(new DateTime(2026, 11, 2), DateTimeKind.Unspecified),
            DateTime.SpecifyKind(new DateTime(2026, 11, 12), DateTimeKind.Unspecified));
        b3.MarkAsReturned(DateTime.SpecifyKind(new DateTime(2026, 11, 8), DateTimeKind.Unspecified));

        // S3 + E4: borrowed 2026-11-03, expected 2026-11-12 (Active)
        var b4 = new Borrowing(
            0,
            s3.Id,
            e4.Id,
            DateTime.SpecifyKind(new DateTime(2026, 11, 3), DateTimeKind.Unspecified),
            DateTime.SpecifyKind(new DateTime(2026, 11, 12), DateTimeKind.Unspecified));

        // S3 + E5: borrowed 2026-11-03, expected 2026-11-12 (Active)
        var b5 = new Borrowing(
            0,
            s3.Id,
            e5.Id,
            DateTime.SpecifyKind(new DateTime(2026, 11, 3), DateTimeKind.Unspecified),
            DateTime.SpecifyKind(new DateTime(2026, 11, 12), DateTimeKind.Unspecified));

        db.Borrowings.AddRange(b1, b3, b4, b5);
        await db.SaveChangesAsync();
    }
}
