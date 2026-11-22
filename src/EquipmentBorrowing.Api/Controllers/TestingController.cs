using EquipmentBorrowing.Api.Data;
using EquipmentBorrowing.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;

namespace EquipmentBorrowing.Api.Controllers;

[ApiController]
[Route("api/v1/testing")]
public class TestingController : ControllerBase
{
    private readonly EquipmentBorrowingDbContext _db;

    public TestingController(EquipmentBorrowingDbContext db)
    {
        _db = db;
    }

    [HttpPost("reset")]
    public async Task<IActionResult> ResetControlledDataset()
    {
        await ControlledDatasetSeeder.ResetAndSeedAsync(_db);
        return Ok(new { message = "Controlled dataset reset successfully (S1-S4, E1-E7)." });
    }

    [HttpGet("health")]
    public IActionResult Health()
    {
        return Ok(new { status = "healthy" });
    }
}
