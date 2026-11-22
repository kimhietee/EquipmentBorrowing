using EquipmentBorrowing.Api.Common;
using EquipmentBorrowing.Application.Services;
using EquipmentBorrowing.Infrastructure;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);

// Read configuration from appsettings, user secrets, and environment variables
var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("Missing ConnectionStrings:Default.");

builder.Services.AddInfrastructure(connectionString);

builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<ISystemClock, HttpAwareSystemClock>();

builder.Services.AddScoped<BorrowEquipmentService>(sp =>
{
    var students = sp.GetRequiredService<EquipmentBorrowing.Application.Interfaces.IStudentRepository>();
    var equipment = sp.GetRequiredService<EquipmentBorrowing.Application.Interfaces.IEquipmentRepository>();
    var borrowings = sp.GetRequiredService<EquipmentBorrowing.Application.Interfaces.IBorrowingRepository>();
    var uow = sp.GetRequiredService<EquipmentBorrowing.Application.Interfaces.IUnitOfWork>();
    var clock = sp.GetRequiredService<ISystemClock>();
    return new BorrowEquipmentService(students, equipment, borrowings, uow, 3, null, () => clock.Today);
});

builder.Services.AddScoped<ReturnEquipmentService>(sp =>
{
    var borrowings = sp.GetRequiredService<EquipmentBorrowing.Application.Interfaces.IBorrowingRepository>();
    var equipment = sp.GetRequiredService<EquipmentBorrowing.Application.Interfaces.IEquipmentRepository>();
    var uow = sp.GetRequiredService<EquipmentBorrowing.Application.Interfaces.IUnitOfWork>();
    var clock = sp.GetRequiredService<ISystemClock>();
    return new ReturnEquipmentService(borrowings, equipment, uow, null, () => clock.Today);
});

builder.Services.AddScoped<StudentManagementService>();
builder.Services.AddScoped<EquipmentManagementService>();
builder.Services.AddScoped<BorrowingQueryService>();

builder.Services.AddControllers(options =>
{
    options.Filters.Add<ApiExceptionFilter>();
})
.ConfigureApiBehaviorOptions(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var errors = context.ModelState.Values
            .SelectMany(v => v.Errors)
            .Select(e => e.ErrorMessage)
            .Where(msg => !string.IsNullOrWhiteSpace(msg));
        var message = string.Join("; ", errors);
        if (string.IsNullOrWhiteSpace(message))
            message = "One or more validation errors occurred.";

        return new BadRequestObjectResult(new ErrorResponse("VALIDATION_FAILED", message));
    };
});

builder.Services.AddOpenApi();

var app = builder.Build();

// Ensure OpenAPI is available
app.MapOpenApi();

app.UseRouting();
app.MapControllers();

// Ensure database is migrated and safe initial data exists
try
{
    using var scope = app.Services.CreateScope();
    await InfrastructureSetup.InitializeDatabaseAsync(scope.ServiceProvider);
}
catch (Exception ex)
{
    app.Logger.LogWarning(ex, "Could not initialize database at API startup. Verify PostgreSQL connection.");
}

app.Run();

// For WebApplicationFactory in integration tests
public partial class Program { }
