using System.Text.Json;
using EquipmentBorrowing.Api.Contracts;
using EquipmentBorrowing.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace EquipmentBorrowing.Tests;

[CollectionDefinition("Lab6Postgres", DisableParallelization = true)]
public class Lab6PostgresCollection : ICollectionFixture<Lab6TestFixture>
{
}

public record DatabaseSnapshot(
    int StudentCount,
    int EquipmentCount,
    int BorrowingCount,
    int AvailableEquipmentCount,
    int ActiveBorrowingCount);

public class Lab6TestFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string FixedDateD = "2026-11-10";
    public const string DateDPlus2 = "2026-11-12";
    public const string DateDMinus1 = "2026-11-09";
    public const string DateDMinus2 = "2026-11-08";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _testConnectionString;

    public string TestConnectionString => _testConnectionString;

    public Lab6TestFixture()
    {
        var userSecretsConfig = new ConfigurationBuilder()
            .AddUserSecrets("79c0898e-6498-434e-b445-f26d621c2941")
            .Build();

        var baseConnection = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? userSecretsConfig.GetConnectionString("Default")
            ?? "Host=localhost;Port=5432;Database=equipment_borrowing;Username=postgres;Password=postgres";

        var npgsqlBuilder = new NpgsqlConnectionStringBuilder(baseConnection)
        {
            Database = "equipment_borrowing_lab6"
        };
        _testConnectionString = npgsqlBuilder.ConnectionString;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = _testConnectionString,
                ["BenchmarkClockDate"] = FixedDateD
            });
        });

        builder.ConfigureServices(services =>
        {
            var descriptor = services.SingleOrDefault(
                d => d.ServiceType == typeof(DbContextOptions<EquipmentBorrowingDbContext>));
            if (descriptor != null)
                services.Remove(descriptor);

            services.AddDbContext<EquipmentBorrowingDbContext>(options =>
                options.UseNpgsql(_testConnectionString));
        });
    }

    public EquipmentBorrowingDbContext CreateFreshDbContext()
    {
        var options = new DbContextOptionsBuilder<EquipmentBorrowingDbContext>()
            .UseNpgsql(_testConnectionString)
            .Options;
        return new EquipmentBorrowingDbContext(options);
    }

    public async Task InitializeAsync()
    {
        await using var db = CreateFreshDbContext();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    public async Task ResetControlledDatasetAsync(HttpClient client)
    {
        var response = await client.PostAsync("/api/v1/testing/reset", null);
        response.EnsureSuccessStatusCode();
    }

    public async Task ClearAllDataAsync()
    {
        await using var db = CreateFreshDbContext();
        db.Borrowings.RemoveRange(await db.Borrowings.ToListAsync());
        db.Equipment.RemoveRange(await db.Equipment.ToListAsync());
        db.Students.RemoveRange(await db.Students.ToListAsync());
        await db.SaveChangesAsync();
    }

    public async Task<DatabaseSnapshot> CaptureDatabaseSnapshotAsync()
    {
        await using var db = CreateFreshDbContext();
        return new DatabaseSnapshot(
            StudentCount: await db.Students.AsNoTracking().CountAsync(),
            EquipmentCount: await db.Equipment.AsNoTracking().CountAsync(),
            BorrowingCount: await db.Borrowings.AsNoTracking().CountAsync(),
            AvailableEquipmentCount: await db.Equipment.AsNoTracking().CountAsync(e => e.IsAvailable),
            ActiveBorrowingCount: await db.Borrowings.AsNoTracking().CountAsync(b => b.Status == Domain.BorrowingStatus.Active));
    }

    public new async Task DisposeAsync()
    {
        if (!string.IsNullOrEmpty(_testConnectionString))
        {
            await using var db = CreateFreshDbContext();
            await db.Database.EnsureDeletedAsync();
        }

        await base.DisposeAsync();
    }
}
