using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EquipmentBorrowing.Api.Common;
using EquipmentBorrowing.Api.Contracts;
using EquipmentBorrowing.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace EquipmentBorrowing.Tests;

public class AcceptanceTestFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _testConnectionString;

    public string TestConnectionString => _testConnectionString;

    public AcceptanceTestFixture()
    {
        var userSecretsConfig = new ConfigurationBuilder()
            .AddUserSecrets("79c0898e-6498-434e-b445-f26d621c2941")
            .Build();

        var baseConnection = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? userSecretsConfig.GetConnectionString("Default")
            ?? "Host=localhost;Port=5432;Database=equipment_borrowing;Username=postgres;Password=postgres";

        var npgsqlBuilder = new NpgsqlConnectionStringBuilder(baseConnection)
        {
            Database = "equipment_borrowing_acceptance"
        };
        _testConnectionString = npgsqlBuilder.ConnectionString;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((context, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = _testConnectionString,
                ["BenchmarkClockDate"] = "2026-11-10"
            });
        });

        builder.ConfigureServices(services =>
        {
            var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(DbContextOptions<EquipmentBorrowingDbContext>));
            if (descriptor != null)
                services.Remove(descriptor);

            services.AddDbContext<EquipmentBorrowingDbContext>(options =>
                options.UseNpgsql(_testConnectionString));
        });
    }

    public async Task InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<EquipmentBorrowingDbContext>()
            .UseNpgsql(_testConnectionString)
            .Options;

        await using var db = new EquipmentBorrowingDbContext(options);
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    public async Task ResetDatasetAsync(HttpClient client)
    {
        var response = await client.PostAsync("/api/v1/testing/reset", null);
        response.EnsureSuccessStatusCode();
    }

    public new async Task DisposeAsync()
    {
        if (!string.IsNullOrEmpty(_testConnectionString))
        {
            var options = new DbContextOptionsBuilder<EquipmentBorrowingDbContext>()
                .UseNpgsql(_testConnectionString)
                .Options;
            await using var db = new EquipmentBorrowingDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }

        await base.DisposeAsync();
    }
}

public class AcceptanceTests_T01_to_T08 : IClassFixture<AcceptanceTestFixture>
{
    private readonly AcceptanceTestFixture _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public AcceptanceTests_T01_to_T08(AcceptanceTestFixture factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task T01_SystemInspection_And_DataAccess()
    {
        await _factory.ResetDatasetAsync(_client);

        // 1. Retrieve machine-readable OpenAPI description (Step 4)
        var openApiResponse = await _client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApiResponse.StatusCode);
        var openApiContent = await openApiResponse.Content.ReadAsStringAsync();
        Assert.Contains("/api/v1/equipment", openApiContent);
        Assert.Contains("/api/v1/students", openApiContent);
        Assert.Contains("/api/v1/borrowings", openApiContent);
        Assert.Contains("/api/v1/checkout-requests", openApiContent);

        // 2. GET equipment, available=true, students, S1, E1 and known borrowing (Step 1)
        var eqAll = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", JsonOptions);
        Assert.NotNull(eqAll);
        Assert.Equal(7, eqAll.Count); // E1 to E7

        var eqAvailable = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment?available=true", JsonOptions);
        Assert.NotNull(eqAvailable);
        Assert.All(eqAvailable, e => Assert.True(e.IsAvailable));
        Assert.DoesNotContain(eqAvailable, e => e.EquipmentCode is "EQ-001" or "EQ-004" or "EQ-005");

        var students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", JsonOptions);
        Assert.NotNull(students);
        Assert.Equal(4, students.Count); // S1 to S4

        var s1 = students.First(s => s.StudentNumber == "ST-100");
        var s1Resp = await _client.GetAsync($"/api/v1/students/{s1.Id}");
        Assert.Equal(HttpStatusCode.OK, s1Resp.StatusCode);

        var e1 = eqAll.First(e => e.EquipmentCode == "EQ-001");
        var e1Resp = await _client.GetAsync($"/api/v1/equipment/{e1.Id}");
        Assert.Equal(HttpStatusCode.OK, e1Resp.StatusCode);

        // Known borrowing: b1
        var borrowings = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings", JsonOptions);
        Assert.NotNull(borrowings);
        Assert.Contains(borrowings, b => b.StudentNumber == "ST-100" && b.EquipmentCode == "EQ-001" && b.Status == "Active");

        // 3. GET S1 and E1 histories and active borrowings (Step 2)
        var s1HistResp = await _client.GetAsync($"/api/v1/students/{s1.Id}/borrowings");
        Assert.Equal(HttpStatusCode.OK, s1HistResp.StatusCode);
        var s1Hist = await s1HistResp.Content.ReadFromJsonAsync<List<BorrowingDto>>(JsonOptions);
        Assert.NotNull(s1Hist);
        Assert.Equal(2, s1Hist.Count); // 1 active, 1 returned

        var e1HistResp = await _client.GetAsync($"/api/v1/equipment/{e1.Id}/borrowings");
        Assert.Equal(HttpStatusCode.OK, e1HistResp.StatusCode);
        var e1Hist = await e1HistResp.Content.ReadFromJsonAsync<List<BorrowingDto>>(JsonOptions);
        Assert.NotNull(e1Hist);
        Assert.Single(e1Hist);

        // 4. GET unknown IDs, empty history, wrong route and unsupported method (Step 3)
        var notFoundStudent = await _client.GetAsync("/api/v1/students/99999");
        Assert.Equal(HttpStatusCode.NotFound, notFoundStudent.StatusCode);

        var s4 = students.First(s => s.StudentNumber == "ST-400"); // 0 borrowings
        var s4HistResp = await _client.GetAsync($"/api/v1/students/{s4.Id}/borrowings");
        Assert.Equal(HttpStatusCode.OK, s4HistResp.StatusCode);
        var s4Hist = await s4HistResp.Content.ReadFromJsonAsync<List<BorrowingDto>>(JsonOptions);
        Assert.NotNull(s4Hist);
        Assert.Empty(s4Hist);

        var badRoute = await _client.GetAsync("/api/v1/unknown-endpoint");
        Assert.Equal(HttpStatusCode.NotFound, badRoute.StatusCode);

        var unsupportedMethod = await _client.PostAsync("/api/v1/borrowings/1", null);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, unsupportedMethod.StatusCode);
    }

    [Fact]
    public async Task T02_StudentManagementLifecycle()
    {
        await _factory.ResetDatasetAsync(_client);

        // 1. POST ST-500 with name and null contact, GET Location; PUT changed name/contact (Step 1)
        var createReq = new RegisterStudentRequest("ST-500", "Evan Vance", null);
        var createResp = await _client.PostAsJsonAsync("/api/v1/students", createReq, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        Assert.NotNull(createResp.Headers.Location);

        var locationUrl = createResp.Headers.Location.ToString();
        var getCreated = await _client.GetFromJsonAsync<StudentDto>(locationUrl, JsonOptions);
        Assert.NotNull(getCreated);
        Assert.Equal("ST-500", getCreated.StudentNumber);
        Assert.Equal("Evan Vance", getCreated.FullName);
        Assert.Null(getCreated.Contact);

        var updateReq = new UpdateStudentRequest(null, "Evan Vance Updated", "evan@school.edu");
        var updateResp = await _client.PutAsJsonAsync(locationUrl, updateReq, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);
        var updated = await updateResp.Content.ReadFromJsonAsync<StudentDto>(JsonOptions);
        Assert.Equal("Evan Vance Updated", updated!.FullName);
        Assert.Equal("evan@school.edu", updated.Contact);

        // 2. Attempt blank name and duplicate st-100 (Step 2)
        var blankNameReq = new RegisterStudentRequest("ST-501", "", null);
        var blankResp = await _client.PostAsJsonAsync("/api/v1/students", blankNameReq, JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, blankResp.StatusCode);

        var dupReq = new RegisterStudentRequest(" st-100 ", "Duplicate Name", null);
        var dupResp = await _client.PostAsJsonAsync("/api/v1/students", dupReq, JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, dupResp.StatusCode);

        // 3. Restrict S1, attempt new issue, return E1, permit S1 and retry a valid issue; set same eligibility again (Step 3)
        var students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", JsonOptions);
        var s1 = students!.First(s => s.StudentNumber == "ST-100");
        var equipments = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", JsonOptions);
        var e2 = equipments!.First(e => e.EquipmentCode == "EQ-002"); // Available

        // Restrict S1
        var restrictResp = await _client.PatchAsJsonAsync($"/api/v1/students/{s1.Id}/eligibility", new UpdateEligibilityRequest(false), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, restrictResp.StatusCode);

        // Attempt new issue for restricted S1 -> 409
        var issueAttempt = await _client.PostAsJsonAsync("/api/v1/borrowings", new CreateBorrowingRequest(s1.Id, e2.Id, "2026-11-15"), JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, issueAttempt.StatusCode);

        // Return E1
        var s1Borrowings = await _client.GetFromJsonAsync<List<BorrowingDto>>($"/api/v1/students/{s1.Id}/borrowings", JsonOptions);
        var activeE1Borrowing = s1Borrowings!.First(b => b.Status == "Active");
        var returnResp = await _client.PostAsync($"/api/v1/borrowings/{activeE1Borrowing.Id}/return", null);
        Assert.Equal(HttpStatusCode.OK, returnResp.StatusCode);

        // Permit S1
        var permitResp = await _client.PatchAsJsonAsync($"/api/v1/students/{s1.Id}/eligibility", new UpdateEligibilityRequest(true), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, permitResp.StatusCode);

        // Retry valid issue -> 201
        var retryIssue = await _client.PostAsJsonAsync("/api/v1/borrowings", new CreateBorrowingRequest(s1.Id, e2.Id, "2026-11-15"), JsonOptions);
        Assert.Equal(HttpStatusCode.Created, retryIssue.StatusCode);

        // Set same eligibility again (idempotent / no-op) -> 200
        var idempotentResp = await _client.PatchAsJsonAsync($"/api/v1/students/{s1.Id}/eligibility", new UpdateEligibilityRequest(true), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, idempotentResp.StatusCode);
    }

    [Fact]
    public async Task T03_EquipmentManagementLifecycle()
    {
        await _factory.ResetDatasetAsync(_client);

        // 1. POST EQ-008 with name and null description; GET Location; PUT edited name (Step 1)
        var createReq = new RegisterEquipmentRequest("EQ-008", "4K Webcam", null);
        var createResp = await _client.PostAsJsonAsync("/api/v1/equipment", createReq, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        Assert.NotNull(createResp.Headers.Location);
        var created = await createResp.Content.ReadFromJsonAsync<EquipmentDto>(JsonOptions);
        Assert.NotNull(created);
        Assert.True(created.IsAvailable);

        var locationUrl = createResp.Headers.Location.ToString();
        var updateReq = new UpdateEquipmentRequest(null, "4K Ultra-Webcam", "Enhanced focus lens");
        var updateResp = await _client.PutAsJsonAsync(locationUrl, updateReq, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);
        var updated = await updateResp.Content.ReadFromJsonAsync<EquipmentDto>(JsonOptions);
        Assert.Equal("4K Ultra-Webcam", updated!.Name);

        // 2. PUT E1 descriptive change; attempt blank name, duplicate eq-001 and isAvailable in update (Step 2)
        var equipments = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", JsonOptions);
        var e1 = equipments!.First(e => e.EquipmentCode == "EQ-001");

        var e1EditResp = await _client.PutAsJsonAsync($"/api/v1/equipment/{e1.Id}", new UpdateEquipmentRequest(null, "Camera Rev 2", "Studio Lens"), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, e1EditResp.StatusCode);

        var blankName = await _client.PutAsJsonAsync($"/api/v1/equipment/{e1.Id}", new UpdateEquipmentRequest(null, "", null), JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, blankName.StatusCode);

        var dupCode = await _client.PostAsJsonAsync("/api/v1/equipment", new RegisterEquipmentRequest(" eq-001 ", "Camera Duplicate", null), JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, dupCode.StatusCode);

        // Attempting to modify protected field isAvailable -> 400
        var protectedPayload = new { name = "Modified Name", isAvailable = true };
        var protectedResp = await _client.PutAsJsonAsync($"/api/v1/equipment/{e1.Id}", protectedPayload);
        Assert.Equal(HttpStatusCode.BadRequest, protectedResp.StatusCode);
    }

    [Fact]
    public async Task T04_SingleItemBorrow_And_Return()
    {
        await _factory.ResetDatasetAsync(_client);

        var students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", JsonOptions);
        var s4 = students!.First(s => s.StudentNumber == "ST-400"); // Dani Ong, 0 active
        var s2 = students!.First(s => s.StudentNumber == "ST-200"); // Ineligible

        var equipments = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", JsonOptions);
        var e2 = equipments!.First(e => e.EquipmentCode == "EQ-002"); // Available
        var e1 = equipments!.First(e => e.EquipmentCode == "EQ-001"); // Unavailable

        // 1. POST S4/E2 due 2026-11-12; GET borrowing (Step 1)
        var borrowReq = new CreateBorrowingRequest(s4.Id, e2.Id, "2026-11-12");
        var borrowResp = await _client.PostAsJsonAsync("/api/v1/borrowings", borrowReq, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, borrowResp.StatusCode);
        Assert.NotNull(borrowResp.Headers.Location);

        var createdBorrowing = await borrowResp.Content.ReadFromJsonAsync<BorrowingDto>(JsonOptions);
        Assert.NotNull(createdBorrowing);
        Assert.Equal("Active", createdBorrowing.Status);

        var getBorrowing = await _client.GetFromJsonAsync<BorrowingDto>($"/api/v1/borrowings/{createdBorrowing.Id}", JsonOptions);
        Assert.NotNull(getBorrowing);
        Assert.Equal("Active", getBorrowing.Status);

        // 2. Attempt ineligible S2, unavailable E1, missing ID and invalid date (Step 2)
        var ineligAttempt = await _client.PostAsJsonAsync("/api/v1/borrowings", new CreateBorrowingRequest(s2.Id, e2.Id, "2026-11-12"), JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, ineligAttempt.StatusCode);

        var unavailAttempt = await _client.PostAsJsonAsync("/api/v1/borrowings", new CreateBorrowingRequest(s4.Id, e1.Id, "2026-11-12"), JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, unavailAttempt.StatusCode);

        var missingAttempt = await _client.PostAsJsonAsync("/api/v1/borrowings", new CreateBorrowingRequest(9999, e2.Id, "2026-11-12"), JsonOptions);
        Assert.Equal(HttpStatusCode.NotFound, missingAttempt.StatusCode);

        var pastDateAttempt = await _client.PostAsJsonAsync("/api/v1/borrowings", new CreateBorrowingRequest(s4.Id, e2.Id, "2026-11-05"), JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, pastDateAttempt.StatusCode);

        // 3. Return created borrowing, GET it, repeat return (Step 3)
        var returnResp = await _client.PostAsync($"/api/v1/borrowings/{createdBorrowing.Id}/return", null);
        Assert.Equal(HttpStatusCode.OK, returnResp.StatusCode);

        var returnedCheck = await _client.GetFromJsonAsync<BorrowingDto>($"/api/v1/borrowings/{createdBorrowing.Id}", JsonOptions);
        Assert.NotNull(returnedCheck);
        Assert.Equal("Returned", returnedCheck.Status);
        Assert.NotNull(returnedCheck.ReturnedDate);

        var repeatReturn = await _client.PostAsync($"/api/v1/borrowings/{createdBorrowing.Id}/return", null);
        Assert.Equal(HttpStatusCode.Conflict, repeatReturn.StatusCode);
    }

    [Fact]
    public async Task T05_MultiItemCheckout_And_AtomicRollback()
    {
        await _factory.ResetDatasetAsync(_client);

        var students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", JsonOptions);
        var s1 = students!.First(s => s.StudentNumber == "ST-100"); // 1 active
        var s2 = students!.First(s => s.StudentNumber == "ST-200"); // Ineligible
        var s3 = students!.First(s => s.StudentNumber == "ST-300"); // 2 active
        var s4 = students!.First(s => s.StudentNumber == "ST-400"); // 0 active

        var equipments = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", JsonOptions);
        var e1 = equipments!.First(e => e.EquipmentCode == "EQ-001"); // Unavailable
        var e2 = equipments!.First(e => e.EquipmentCode == "EQ-002"); // Available
        var e3 = equipments!.First(e => e.EquipmentCode == "EQ-003"); // Available
        var e6 = equipments!.First(e => e.EquipmentCode == "EQ-006"); // Available
        var e7 = equipments!.First(e => e.EquipmentCode == "EQ-007"); // Available

        // 1. Checkout S4 E2/E6 due 2026-11-12; inspect records (Step 1)
        var co1 = new CheckoutRequest(s4.Id, new List<int> { e2.Id, e6.Id }, "2026-11-12");
        var co1Resp = await _client.PostAsJsonAsync("/api/v1/checkout-requests", co1, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, co1Resp.StatusCode);
        var co1Body = await co1Resp.Content.ReadFromJsonAsync<CheckoutResponse>(JsonOptions);
        Assert.NotNull(co1Body);
        Assert.Equal(2, co1Body.Borrowings.Count);

        // 2a. Reset; use API-10 for S3 (two active items) plus E2: exactly three active items (Step 2a)
        await _factory.ResetDatasetAsync(_client);
        students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", JsonOptions);
        equipments = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", JsonOptions);
        s3 = students!.First(s => s.StudentNumber == "ST-300");
        e2 = equipments!.First(e => e.EquipmentCode == "EQ-002");

        var issue2a = await _client.PostAsJsonAsync("/api/v1/borrowings", new CreateBorrowingRequest(s3.Id, e2.Id, "2026-11-12"), JsonOptions);
        Assert.Equal(HttpStatusCode.Created, issue2a.StatusCode);
        var s3Hist = await _client.GetFromJsonAsync<List<BorrowingDto>>($"/api/v1/students/{s3.Id}/borrowings", JsonOptions);
        Assert.Equal(3, s3Hist!.Count(b => b.Status == "Active"));

        // 2b. Reset; use API-11 for S1 (one active item) plus E2/E6: exactly three active items (Step 2b)
        await _factory.ResetDatasetAsync(_client);
        students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", JsonOptions);
        equipments = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", JsonOptions);
        s1 = students!.First(s => s.StudentNumber == "ST-100");
        e2 = equipments!.First(e => e.EquipmentCode == "EQ-002");
        e6 = equipments!.First(e => e.EquipmentCode == "EQ-006");

        var co2b = await _client.PostAsJsonAsync("/api/v1/checkout-requests", new CheckoutRequest(s1.Id, new List<int> { e2.Id, e6.Id }, "2026-11-12"), JsonOptions);
        Assert.Equal(HttpStatusCode.Created, co2b.StatusCode);
        var s1Hist = await _client.GetFromJsonAsync<List<BorrowingDto>>($"/api/v1/students/{s1.Id}/borrowings", JsonOptions);
        Assert.Equal(3, s1Hist!.Count(b => b.Status == "Active"));

        // 2c. Reset; use API-11 for S3 (two active items) plus E2/E6: reject as over-limit (409) (Step 2c)
        await _factory.ResetDatasetAsync(_client);
        students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", JsonOptions);
        equipments = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", JsonOptions);
        s3 = students!.First(s => s.StudentNumber == "ST-300");
        e2 = equipments!.First(e => e.EquipmentCode == "EQ-002");
        e6 = equipments!.First(e => e.EquipmentCode == "EQ-006");

        var co2c = await _client.PostAsJsonAsync("/api/v1/checkout-requests", new CheckoutRequest(s3.Id, new List<int> { e2.Id, e6.Id }, "2026-11-12"), JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, co2c.StatusCode);

        // 3. Reset; submit duplicates, one item, E1+E2, S2, missing ID and invalid date individually (Step 3)
        await _factory.ResetDatasetAsync(_client);
        students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", JsonOptions);
        equipments = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", JsonOptions);
        s4 = students!.First(s => s.StudentNumber == "ST-400");
        s2 = students!.First(s => s.StudentNumber == "ST-200");
        e1 = equipments!.First(e => e.EquipmentCode == "EQ-001");
        e2 = equipments!.First(e => e.EquipmentCode == "EQ-002");
        e6 = equipments!.First(e => e.EquipmentCode == "EQ-006");

        // Duplicates -> 400
        var dupReq = await _client.PostAsJsonAsync("/api/v1/checkout-requests", new CheckoutRequest(s4.Id, new List<int> { e2.Id, e2.Id }, "2026-11-12"), JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, dupReq.StatusCode);

        // One item -> 400
        var oneItem = await _client.PostAsJsonAsync("/api/v1/checkout-requests", new CheckoutRequest(s4.Id, new List<int> { e2.Id }, "2026-11-12"), JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, oneItem.StatusCode);

        // E1 (unavailable) + E2 (available) -> 409
        var unavailReq = await _client.PostAsJsonAsync("/api/v1/checkout-requests", new CheckoutRequest(s4.Id, new List<int> { e1.Id, e2.Id }, "2026-11-12"), JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, unavailReq.StatusCode);

        // Verify atomic rollback: E2 remains available
        var e2Check = await _client.GetFromJsonAsync<EquipmentDto>($"/api/v1/equipment/{e2.Id}", JsonOptions);
        Assert.True(e2Check!.IsAvailable);

        // Ineligible S2 -> 409
        var inelig = await _client.PostAsJsonAsync("/api/v1/checkout-requests", new CheckoutRequest(s2.Id, new List<int> { e2.Id, e6.Id }, "2026-11-12"), JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, inelig.StatusCode);

        // Missing student ID -> 404
        var missingStudent = await _client.PostAsJsonAsync("/api/v1/checkout-requests", new CheckoutRequest(9999, new List<int> { e2.Id, e6.Id }, "2026-11-12"), JsonOptions);
        Assert.Equal(HttpStatusCode.NotFound, missingStudent.StatusCode);

        // Invalid date -> 400
        var invalidDate = await _client.PostAsJsonAsync("/api/v1/checkout-requests", new CheckoutRequest(s4.Id, new List<int> { e2.Id, e6.Id }, "2026-11-05"), JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, invalidDate.StatusCode);
    }

    [Fact]
    public async Task T06_BorrowingsSearch_Filter_Sort_And_History()
    {
        await _factory.ResetDatasetAsync(_client);

        var students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", JsonOptions);
        var s1 = students!.First(s => s.StudentNumber == "ST-100");
        var s4 = students!.First(s => s.StudentNumber == "ST-400");

        var equipments = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", JsonOptions);
        var e1 = equipments!.First(e => e.EquipmentCode == "EQ-001");
        var e3 = equipments!.First(e => e.EquipmentCode == "EQ-003");

        // 1. GET S1/S4 and E1/E3 histories, then unknown IDs (Step 1)
        var s1Hist = await _client.GetFromJsonAsync<List<BorrowingDto>>($"/api/v1/students/{s1.Id}/borrowings", JsonOptions);
        Assert.Equal(2, s1Hist!.Count);

        var s4Hist = await _client.GetFromJsonAsync<List<BorrowingDto>>($"/api/v1/students/{s4.Id}/borrowings", JsonOptions);
        Assert.Empty(s4Hist!);

        var e1Hist = await _client.GetFromJsonAsync<List<BorrowingDto>>($"/api/v1/equipment/{e1.Id}/borrowings", JsonOptions);
        Assert.Single(e1Hist!);

        var e3Hist = await _client.GetFromJsonAsync<List<BorrowingDto>>($"/api/v1/equipment/{e3.Id}/borrowings", JsonOptions);
        Assert.Single(e3Hist!);

        var unknownStudent = await _client.GetAsync("/api/v1/students/99999/borrowings");
        Assert.Equal(HttpStatusCode.NotFound, unknownStudent.StatusCode);

        // 2. Search partial mixed-case name, student number and equipment name; filter each status; sort both dates both directions (Step 2)
        var nameSearch = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?search=aDa", JsonOptions);
        Assert.NotEmpty(nameSearch!);
        Assert.All(nameSearch!, b => Assert.Contains("Ada", b.StudentName, StringComparison.OrdinalIgnoreCase));

        var numSearch = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?search=ST-300", JsonOptions);
        Assert.NotEmpty(numSearch!);
        Assert.All(numSearch!, b => Assert.Equal("ST-300", b.StudentNumber));

        var equipSearch = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?search=camera", JsonOptions);
        Assert.NotEmpty(equipSearch!);
        Assert.All(equipSearch!, b => Assert.Contains("Camera", b.EquipmentName, StringComparison.OrdinalIgnoreCase));

        // Filter status
        var activeOnly = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?status=Active", JsonOptions);
        Assert.All(activeOnly!, b => Assert.Equal("Active", b.Status));

        var returnedOnly = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?status=Returned", JsonOptions);
        Assert.All(returnedOnly!, b => Assert.Equal("Returned", b.Status));

        // Sort both dates both directions
        var sortDateAsc = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?sort=borrowedDate&direction=asc", JsonOptions);
        Assert.NotEmpty(sortDateAsc!);

        var sortDateDesc = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?sort=borrowedDate&direction=desc", JsonOptions);
        Assert.NotEmpty(sortDateDesc!);

        var sortExpAsc = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?sort=expectedReturnDate&direction=asc", JsonOptions);
        Assert.NotEmpty(sortExpAsc!);

        var sortExpDesc = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?sort=expectedReturnDate&direction=desc", JsonOptions);
        Assert.NotEmpty(sortExpDesc!);

        // 3. Combine filters and reset; request no matches and invalid status (Step 3)
        var combined = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?search=Ada&status=Active&sort=borrowedDate&direction=asc", JsonOptions);
        Assert.NotEmpty(combined!);
        Assert.All(combined!, b => {
            Assert.Contains("Ada", b.StudentName, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("Active", b.Status);
        });

        var noMatches = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?search=NonExistentQuery12345", JsonOptions);
        Assert.Empty(noMatches!);

        var invalidStatus = await _client.GetAsync("/api/v1/borrowings?status=InvalidStatusValue");
        Assert.Equal(HttpStatusCode.BadRequest, invalidStatus.StatusCode);
    }

    [Fact]
    public async Task T07_DesktopApiClient_Simulation()
    {
        await _factory.ResetDatasetAsync(_client);

        // 1. Initial fresh read via HTTP
        var eqResp = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", JsonOptions);
        Assert.NotNull(eqResp);
        var availableBefore = eqResp.Count(e => e.IsAvailable);

        var students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", JsonOptions);
        var s4 = students!.First(s => s.StudentNumber == "ST-400");
        var freeItem = eqResp.First(e => e.IsAvailable);

        // 2. Perform checkout through API
        var checkoutResp = await _client.PostAsJsonAsync("/api/v1/borrowings", new CreateBorrowingRequest(s4.Id, freeItem.Id, "2026-11-14"), JsonOptions);
        Assert.Equal(HttpStatusCode.Created, checkoutResp.StatusCode);

        // 3. Independent client / UI refresh reflects latest database status
        var eqUpdated = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", JsonOptions);
        Assert.NotNull(eqUpdated);
        var availableAfter = eqUpdated.Count(e => e.IsAvailable);
        Assert.Equal(availableBefore - 1, availableAfter);

        var itemCheck = eqUpdated.First(e => e.Id == freeItem.Id);
        Assert.False(itemCheck.IsAvailable);
    }

    [Fact]
    public async Task T08_FaultTolerance_And_SafeErrorHandling()
    {
        await _factory.ResetDatasetAsync(_client);

        // 1. Safe error response format check (code and message fields present)
        var invalidReq = await _client.PostAsJsonAsync("/api/v1/students", new RegisterStudentRequest("", "", null), JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, invalidReq.StatusCode);
        var error = await invalidReq.Content.ReadFromJsonAsync<ErrorResponse>(JsonOptions);
        Assert.NotNull(error);
        Assert.NotEmpty(error.Code);
        Assert.NotEmpty(error.Message);

        // Verify credentials, connection strings, or stack traces are not leaked
        Assert.DoesNotContain("Host=", error.Message);
        Assert.DoesNotContain("Password=", error.Message);
        Assert.DoesNotContain("Npgsql", error.Message);
        Assert.DoesNotContain("at EquipmentBorrowing", error.Message);

        // 2. Health check endpoint confirms API is operational
        var healthResp = await _client.GetAsync("/api/v1/testing/health");
        Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);

        // 3. Verify clean recovery: API continues to process valid transactions reliably
        var students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", JsonOptions);
        Assert.NotNull(students);
        Assert.Equal(4, students.Count);
    }
}
