using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EquipmentBorrowing.Api.Common;
using EquipmentBorrowing.Api.Contracts;
using EquipmentBorrowing.Application.Models;
using EquipmentBorrowing.Application.Services;
using EquipmentBorrowing.Desktop.Services;
using EquipmentBorrowing.Domain;
using EquipmentBorrowing.Infrastructure.Persistence;
using EquipmentBorrowing.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EquipmentBorrowing.Tests;

[Collection("Lab6Postgres")]
public class Lab6EdgeCaseAndIntegrityTests
{
    private readonly Lab6TestFixture _fixture;
    private readonly HttpClient _client;

    public Lab6EdgeCaseAndIntegrityTests(Lab6TestFixture fixture)
    {
        _fixture = fixture;
        _client = fixture.CreateClient();
    }

    [Fact]
    public async Task TC6_E01_NormalizedUniqueness_ApiRejectsVariants_AndPostgresRejectsDirectBypass()
    {
        await _fixture.ResetControlledDatasetAsync(_client);
        var before = await _fixture.CaptureDatabaseSnapshotAsync();

        var students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", Lab6TestFixture.JsonOptions);
        var equipment = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", Lab6TestFixture.JsonOptions);
        var s4 = students!.Single(s => s.StudentNumber == "ST-400");
        var e2 = equipment!.Single(e => e.EquipmentCode == "EQ-002");

        // API create/update case & whitespace variants -> 409
        var createDupStudent = await _client.PostAsJsonAsync(
            "/api/v1/students",
            new RegisterStudentRequest("  st-100  ", "Variant Student", null),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, createDupStudent.StatusCode);

        var updateDupStudent = await _client.PutAsJsonAsync(
            $"/api/v1/students/{s4.Id}",
            new UpdateStudentRequest("  st-100  ", "Dani Ong", null),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, updateDupStudent.StatusCode);

        var createDupEquip = await _client.PostAsJsonAsync(
            "/api/v1/equipment",
            new RegisterEquipmentRequest("  eq-001  ", "Variant Camera", null),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, createDupEquip.StatusCode);

        var updateDupEquip = await _client.PutAsJsonAsync(
            $"/api/v1/equipment/{e2.Id}",
            new UpdateEquipmentRequest("  eq-001  ", "Laptop", null),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, updateDupEquip.StatusCode);

        // Direct PostgreSQL bypass attempt must be rejected by real unique indexes (SQLSTATE 23505)
        await using (var directDb = _fixture.CreateFreshDbContext())
        {
            directDb.Students.Add(new Student(0, "  st-100  ", "Direct Bypass Student"));
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => directDb.SaveChangesAsync());
            var pgEx = Assert.IsType<PostgresException>(ex.InnerException);
            Assert.Equal(PostgresErrorCodes.UniqueViolation, pgEx.SqlState);
        }

        await using (var directDb = _fixture.CreateFreshDbContext())
        {
            directDb.Equipment.Add(new Equipment(0, "  eq-001  ", "Direct Bypass Equipment"));
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => directDb.SaveChangesAsync());
            var pgEx = Assert.IsType<PostgresException>(ex.InnerException);
            Assert.Equal(PostgresErrorCodes.UniqueViolation, pgEx.SqlState);
        }

        // Fresh DB counts unchanged
        var after = await _fixture.CaptureDatabaseSnapshotAsync();
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task TC6_E02_LimitBoundaries_ExactLimitSucceeds_OverLimitRejectsWithoutPartialWrites()
    {
        // Subcase 1: Reset; S3 (2 active) + E2 via API-10 -> 201 (exact 3 active)
        await _fixture.ResetControlledDatasetAsync(_client);
        var students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", Lab6TestFixture.JsonOptions);
        var equipment = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", Lab6TestFixture.JsonOptions);
        var s3 = students!.Single(s => s.StudentNumber == "ST-300");
        var e2 = equipment!.Single(e => e.EquipmentCode == "EQ-002");

        var singleResp = await _client.PostAsJsonAsync(
            "/api/v1/borrowings",
            new CreateBorrowingRequest(s3.Id, e2.Id, Lab6TestFixture.DateDPlus2),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, singleResp.StatusCode);

        await using (var freshDb = _fixture.CreateFreshDbContext())
        {
            Assert.Equal(3, await freshDb.Borrowings.AsNoTracking().CountAsync(b => b.StudentId == s3.Id && b.Status == BorrowingStatus.Active));
            Assert.False((await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == e2.Id)).IsAvailable);
        }

        // Subcase 2: Reset; S1 (1 active) + E2/E6 via API-11 -> 201 (exact 3 active)
        await _fixture.ResetControlledDatasetAsync(_client);
        students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", Lab6TestFixture.JsonOptions);
        equipment = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", Lab6TestFixture.JsonOptions);
        var s1 = students!.Single(s => s.StudentNumber == "ST-100");
        e2 = equipment!.Single(e => e.EquipmentCode == "EQ-002");
        var e6 = equipment!.Single(e => e.EquipmentCode == "EQ-006");

        var multiOkResp = await _client.PostAsJsonAsync(
            "/api/v1/checkout-requests",
            new CheckoutRequest(s1.Id, new List<int> { e2.Id, e6.Id }, Lab6TestFixture.DateDPlus2),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, multiOkResp.StatusCode);

        await using (var freshDb = _fixture.CreateFreshDbContext())
        {
            Assert.Equal(3, await freshDb.Borrowings.AsNoTracking().CountAsync(b => b.StudentId == s1.Id && b.Status == BorrowingStatus.Active));
            Assert.False((await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == e2.Id)).IsAvailable);
            Assert.False((await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == e6.Id)).IsAvailable);
        }

        // Subcase 3: Reset; S3 (2 active) + E2/E6 via API-11 -> 409 over-limit (zero partial writes)
        await _fixture.ResetControlledDatasetAsync(_client);
        var baseline = await _fixture.CaptureDatabaseSnapshotAsync();
        students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", Lab6TestFixture.JsonOptions);
        equipment = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", Lab6TestFixture.JsonOptions);
        s3 = students!.Single(s => s.StudentNumber == "ST-300");
        e2 = equipment!.Single(e => e.EquipmentCode == "EQ-002");
        e6 = equipment!.Single(e => e.EquipmentCode == "EQ-006");

        var overLimitResp = await _client.PostAsJsonAsync(
            "/api/v1/checkout-requests",
            new CheckoutRequest(s3.Id, new List<int> { e2.Id, e6.Id }, Lab6TestFixture.DateDPlus2),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, overLimitResp.StatusCode);

        var afterOverLimit = await _fixture.CaptureDatabaseSnapshotAsync();
        Assert.Equal(baseline, afterOverLimit);
        await using (var freshDb = _fixture.CreateFreshDbContext())
        {
            Assert.True((await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == e2.Id)).IsAvailable);
            Assert.True((await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == e6.Id)).IsAvailable);
        }
    }

    [Fact]
    public async Task TC6_E03_ProtocolErrors_Returns400_404_405_409_WithSafeErrorBodies_AndUnchangedDb()
    {
        await _fixture.ResetControlledDatasetAsync(_client);
        var baseline = await _fixture.CaptureDatabaseSnapshotAsync();

        var students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", Lab6TestFixture.JsonOptions);
        var equipment = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", Lab6TestFixture.JsonOptions);
        var s2 = students!.Single(s => s.StudentNumber == "ST-200");
        var s4 = students!.Single(s => s.StudentNumber == "ST-400");
        var e1 = equipment!.Single(e => e.EquipmentCode == "EQ-001");
        var e2 = equipment!.Single(e => e.EquipmentCode == "EQ-002");

        // 400: Invalid JSON syntax
        var badJsonResp = await _client.PostAsync(
            "/api/v1/students",
            new StringContent("{invalid-json", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, badJsonResp.StatusCode);
        await AssertSafeErrorBodyAsync(badJsonResp);

        // 400: Invalid date (same day as D = 2026-11-10)
        var badDateResp = await _client.PostAsJsonAsync(
            "/api/v1/borrowings",
            new CreateBorrowingRequest(s4.Id, e2.Id, Lab6TestFixture.FixedDateD),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, badDateResp.StatusCode);
        await AssertSafeErrorBodyAsync(badDateResp);

        // 400: Unsupported status query
        var badStatusResp = await _client.GetAsync("/api/v1/borrowings?status=InvalidStatus");
        Assert.Equal(HttpStatusCode.BadRequest, badStatusResp.StatusCode);
        await AssertSafeErrorBodyAsync(badStatusResp);

        // 400: Fewer than two items in multi-item checkout
        var oneItemResp = await _client.PostAsJsonAsync(
            "/api/v1/checkout-requests",
            new CheckoutRequest(s4.Id, new List<int> { e2.Id }, Lab6TestFixture.DateDPlus2),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, oneItemResp.StatusCode);
        await AssertSafeErrorBodyAsync(oneItemResp);

        // 404: Missing resource & unknown route
        var missingResource = await _client.GetAsync("/api/v1/students/999999");
        Assert.Equal(HttpStatusCode.NotFound, missingResource.StatusCode);
        await AssertSafeErrorBodyAsync(missingResource);

        var unknownRoute = await _client.GetAsync("/api/v1/nonexistent-route");
        Assert.Equal(HttpStatusCode.NotFound, unknownRoute.StatusCode);

        // 405: Unsupported method on known route
        var wrongMethod = await _client.PostAsync("/api/v1/borrowings/1", null);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, wrongMethod.StatusCode);

        // 409: Business conflicts (ineligible S2 & unavailable E1)
        var ineligResp = await _client.PostAsJsonAsync(
            "/api/v1/borrowings",
            new CreateBorrowingRequest(s2.Id, e2.Id, Lab6TestFixture.DateDPlus2),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, ineligResp.StatusCode);
        await AssertSafeErrorBodyAsync(ineligResp);

        var unavailResp = await _client.PostAsJsonAsync(
            "/api/v1/borrowings",
            new CreateBorrowingRequest(s4.Id, e1.Id, Lab6TestFixture.DateDPlus2),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, unavailResp.StatusCode);
        await AssertSafeErrorBodyAsync(unavailResp);

        // Fresh DB unchanged
        var after = await _fixture.CaptureDatabaseSnapshotAsync();
        Assert.Equal(baseline, after);
    }

    [Fact]
    public async Task TC6_E04_PostgresRollback_FailureAfterWriteInsideTransaction_LeavesFreshDbUnchanged()
    {
        await _fixture.ResetControlledDatasetAsync(_client);
        var baseline = await _fixture.CaptureDatabaseSnapshotAsync();

        var students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", Lab6TestFixture.JsonOptions);
        var equipment = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", Lab6TestFixture.JsonOptions);
        var s4 = students!.Single(s => s.StudentNumber == "ST-400");
        var e2 = equipment!.Single(e => e.EquipmentCode == "EQ-002");
        var e6 = equipment!.Single(e => e.EquipmentCode == "EQ-006");

        bool faultReachedAfterWrite = false;

        // Execute multi-item checkout inside a real PostgreSQL transaction and induce failure AFTER SaveChangesAsync
        await using (var txDb = _fixture.CreateFreshDbContext())
        {
            var borrowSvc = new BorrowEquipmentService(
                new EfStudentRepository(txDb),
                new EfEquipmentRepository(txDb),
                new EfBorrowingRepository(txDb),
                new EfUnitOfWork(txDb),
                clock: () => new DateTime(2026, 11, 10));

            var result = await borrowSvc.CheckoutMultipleAsync(
                s4.Id,
                new[] { e2.Id, e6.Id },
                new DateTime(2026, 11, 12),
                beforeCommitHook: async ct =>
                {
                    // Confirm rows were actually written inside the uncommitted PostgreSQL transaction
                    var stagedCount = await txDb.Borrowings.CountAsync(b => b.StudentId == s4.Id, ct);
                    Assert.Equal(2, stagedCount);
                    faultReachedAfterWrite = true;
                    throw new InvalidOperationException("Simulated PostgreSQL failure after in-transaction write.");
                });

            Assert.False(result.Success);
            Assert.Equal(OperationStatus.Failure, result.Status);
        }

        Assert.True(faultReachedAfterWrite);

        // Dispose context above, then query brand-new independent PostgreSQL connection
        var after = await _fixture.CaptureDatabaseSnapshotAsync();
        Assert.Equal(baseline, after);

        await using var freshDb = _fixture.CreateFreshDbContext();
        Assert.Empty(await freshDb.Borrowings.AsNoTracking().Where(b => b.StudentId == s4.Id).ToListAsync());
        Assert.True((await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == e2.Id)).IsAvailable);
        Assert.True((await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == e6.Id)).IsAvailable);
    }

    [Fact]
    public async Task TC6_E05_StaleAndConflictingState_ApiRejectsStale_AndPostgresRejectsSecondActiveRow()
    {
        await _fixture.ResetControlledDatasetAsync(_client);

        var students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", Lab6TestFixture.JsonOptions);
        var equipment = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", Lab6TestFixture.JsonOptions);
        var s1 = students!.Single(s => s.StudentNumber == "ST-100");
        var s4 = students!.Single(s => s.StudentNumber == "ST-400");
        var e2 = equipment!.Single(e => e.EquipmentCode == "EQ-002");
        var e6 = equipment!.Single(e => e.EquipmentCode == "EQ-006");

        // 1. Observe E2 available
        Assert.True(e2.IsAvailable);

        // 2. Issue E2 to S4 -> 201
        var firstIssue = await _client.PostAsJsonAsync(
            "/api/v1/borrowings",
            new CreateBorrowingRequest(s4.Id, e2.Id, Lab6TestFixture.DateDPlus2),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, firstIssue.StatusCode);

        // 3. Submit stale multi-item request for S1 requesting E2 + E6 -> 409, and E6 stays available
        var staleMulti = await _client.PostAsJsonAsync(
            "/api/v1/checkout-requests",
            new CheckoutRequest(s1.Id, new List<int> { e2.Id, e6.Id }, Lab6TestFixture.DateDPlus2),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, staleMulti.StatusCode);

        // 4. Directly attempt second active borrowing row for E2 in PostgreSQL -> filtered unique index rejects (23505)
        await using (var directDb = _fixture.CreateFreshDbContext())
        {
            directDb.Borrowings.Add(new Borrowing(
                0,
                s1.Id,
                e2.Id,
                DateTime.SpecifyKind(new DateTime(2026, 11, 10), DateTimeKind.Unspecified),
                DateTime.SpecifyKind(new DateTime(2026, 11, 12), DateTimeKind.Unspecified)));

            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => directDb.SaveChangesAsync());
            var pgEx = Assert.IsType<PostgresException>(ex.InnerException);
            Assert.Equal(PostgresErrorCodes.UniqueViolation, pgEx.SqlState);
        }

        // Fresh DB check: exactly one active E2 record, E6 remains available
        await using var freshDb = _fixture.CreateFreshDbContext();
        Assert.Equal(1, await freshDb.Borrowings.AsNoTracking().CountAsync(b => b.EquipmentId == e2.Id && b.Status == BorrowingStatus.Active));
        Assert.True((await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == e6.Id)).IsAvailable);
    }

    [Fact]
    public async Task TC6_E06_OptionalAndProtectedFields_ClearsNulls_RejectsBlankDuplicateAndProtected()
    {
        await _fixture.ResetControlledDatasetAsync(_client);

        var students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", Lab6TestFixture.JsonOptions);
        var equipment = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", Lab6TestFixture.JsonOptions);
        var s1 = students!.Single(s => s.StudentNumber == "ST-100");
        var e1 = equipment!.Single(e => e.EquipmentCode == "EQ-001");

        // Set then clear optional contact with null
        var setContact = await _client.PutAsJsonAsync(
            $"/api/v1/students/{s1.Id}",
            new UpdateStudentRequest("ST-100", "Ada Cruz", "ada@campus.edu"),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, setContact.StatusCode);

        var clearContact = await _client.PutAsJsonAsync(
            $"/api/v1/students/{s1.Id}",
            new UpdateStudentRequest("ST-100", "Ada Cruz", null),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, clearContact.StatusCode);
        var clearedStudent = await clearContact.Content.ReadFromJsonAsync<StudentDto>(Lab6TestFixture.JsonOptions);
        Assert.Null(clearedStudent!.Contact);

        // Set then clear optional equipment description with null
        var setDesc = await _client.PutAsJsonAsync(
            $"/api/v1/equipment/{e1.Id}",
            new UpdateEquipmentRequest("EQ-001", "Camera", "DSLR Body"),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, setDesc.StatusCode);

        var clearDesc = await _client.PutAsJsonAsync(
            $"/api/v1/equipment/{e1.Id}",
            new UpdateEquipmentRequest("EQ-001", "Camera", null),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, clearDesc.StatusCode);
        var clearedEquip = await clearDesc.Content.ReadFromJsonAsync<EquipmentDto>(Lab6TestFixture.JsonOptions);
        Assert.Null(clearedEquip!.Description);

        // Blank required field -> 400
        var blankStudentName = await _client.PutAsJsonAsync(
            $"/api/v1/students/{s1.Id}",
            new UpdateStudentRequest("ST-100", "   ", null),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, blankStudentName.StatusCode);

        // Duplicate code -> 409
        var dupEquipCode = await _client.PutAsJsonAsync(
            $"/api/v1/equipment/{e1.Id}",
            new UpdateEquipmentRequest("EQ-002", "Camera", null),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, dupEquipCode.StatusCode);

        // Protected field isAvailable -> 400
        var protectedFieldResp = await _client.PutAsJsonAsync(
            $"/api/v1/equipment/{e1.Id}",
            new { equipmentCode = "EQ-001", name = "Camera", description = (string?)null, isAvailable = true });
        Assert.Equal(HttpStatusCode.BadRequest, protectedFieldResp.StatusCode);

        // Fresh DB check: nulls persisted, E1 remains unavailable with history intact
        await using var freshDb = _fixture.CreateFreshDbContext();
        var dbS1 = await freshDb.Students.AsNoTracking().SingleAsync(s => s.Id == s1.Id);
        var dbE1 = await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == e1.Id);
        Assert.Null(dbS1.Contact);
        Assert.Null(dbE1.Description);
        Assert.False(dbE1.IsAvailable);
        Assert.Equal(1, await freshDb.Borrowings.AsNoTracking().CountAsync(b => b.EquipmentId == e1.Id && b.Status == BorrowingStatus.Active));
    }

    [Fact]
    public async Task TC6_E07a_TransportUnreachable_ClientReportsNoHttpResponse()
    {
        var handler = new StubHttpMessageHandler(_ => throw new HttpRequestException("Connection refused"));
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:59999/") };
        var apiClient = new EquipmentBorrowingApiClient(httpClient);

        var result = await apiClient.GetEquipmentAsync();
        Assert.False(result.Success);
        Assert.True(result.IsUnreachable);
        Assert.Null(result.StatusCode);
        Assert.False(result.IsServerError);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task TC6_E07b_ReachableServer500_ClientReportsSafeServerError()
    {
        var handler = new StubHttpMessageHandler(_ =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                Content = new StringContent(
                    "{\"code\":\"SERVER_ERROR\",\"message\":\"A database error occurred while processing the request.\"}",
                    Encoding.UTF8,
                    "application/json")
            };
            return Task.FromResult(resp);
        });

        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5112/") };
        var apiClient = new EquipmentBorrowingApiClient(httpClient);

        var result = await apiClient.GetEquipmentAsync();
        Assert.False(result.Success);
        Assert.False(result.IsUnreachable);
        Assert.True(result.IsServerError);
        Assert.Equal(HttpStatusCode.InternalServerError, result.StatusCode);
        Assert.DoesNotContain("Password=", result.Message);
        Assert.DoesNotContain("StackTrace", result.Message);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task TC6_E07c_LostCommitAcknowledgement_ClientReportsUnknownOutcome_NoAutoRetry_FreshDbVerified()
    {
        await _fixture.ResetControlledDatasetAsync(_client);

        var students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", Lab6TestFixture.JsonOptions);
        var equipment = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", Lab6TestFixture.JsonOptions);
        var s4 = students!.Single(s => s.StudentNumber == "ST-400");
        var e2 = equipment!.Single(e => e.EquipmentCode == "EQ-002");

        // Simulate a write that actually commits on the real API/PostgreSQL, then drops the connection before the client receives the HTTP acknowledgement
        int attempts = 0;
        var dropAfterCommitHandler = new StubHttpMessageHandler(async req =>
        {
            attempts++;
            // Forward the real write to PostgreSQL via the live test server
            var forward = new HttpRequestMessage(req.Method, req.RequestUri!.PathAndQuery)
            {
                Content = req.Content
            };
            var realResp = await _client.SendAsync(forward);
            realResp.EnsureSuccessStatusCode();

            // Simulate lost acknowledgement after commit
            throw new TaskCanceledException("Connection timed out while awaiting commit acknowledgement.");
        });

        using var httpClient = new HttpClient(dropAfterCommitHandler) { BaseAddress = new Uri("http://localhost:5112/") };
        var apiClient = new EquipmentBorrowingApiClient(httpClient);

        var writeResult = await apiClient.CreateBorrowingAsync(s4.Id, e2.Id, new DateTime(2026, 11, 12));

        // Must NOT auto-retry
        Assert.Equal(1, attempts);
        Assert.False(writeResult.Success);
        Assert.Null(writeResult.StatusCode);

        // Must explicitly identify an unknown commit outcome (not claim rollback!)
        Assert.True(writeResult.IsUnknownOutcome);
        Assert.False(writeResult.IsUnreachable);
        Assert.Contains("unknown", writeResult.Message, StringComparison.OrdinalIgnoreCase);

        // Fresh independent PostgreSQL read proves the commit actually succeeded all-or-nothing
        await using var freshDb = _fixture.CreateFreshDbContext();
        Assert.Equal(1, await freshDb.Borrowings.AsNoTracking().CountAsync(b => b.StudentId == s4.Id && b.EquipmentId == e2.Id && b.Status == BorrowingStatus.Active));
        Assert.False((await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == e2.Id)).IsAvailable);
    }

    [Fact]
    public async Task TC6_E08_FreshConnectionsAndPersistence_SurvivesDisposedContexts()
    {
        await _fixture.ResetControlledDatasetAsync(_client);

        // 1. Create student & equipment, issue borrowing via HTTP
        var stResp = await _client.PostAsJsonAsync(
            "/api/v1/students",
            new RegisterStudentRequest("ST-808", "Persist Tester", "persist@campus.edu"),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, stResp.StatusCode);
        var student = await stResp.Content.ReadFromJsonAsync<StudentDto>(Lab6TestFixture.JsonOptions);

        var eqResp = await _client.PostAsJsonAsync(
            "/api/v1/equipment",
            new RegisterEquipmentRequest("EQ-808", "Signal Generator", "Lab bench unit"),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, eqResp.StatusCode);
        var equip = await eqResp.Content.ReadFromJsonAsync<EquipmentDto>(Lab6TestFixture.JsonOptions);

        var borrowResp = await _client.PostAsJsonAsync(
            "/api/v1/borrowings",
            new CreateBorrowingRequest(student!.Id, equip!.Id, Lab6TestFixture.DateDPlus2),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, borrowResp.StatusCode);
        var borrowing = await borrowResp.Content.ReadFromJsonAsync<BorrowingDto>(Lab6TestFixture.JsonOptions);

        // 2. Verify all state through a brand-new PostgreSQL connection/context
        await using (var freshDb1 = _fixture.CreateFreshDbContext())
        {
            var dbSt = await freshDb1.Students.AsNoTracking().SingleOrDefaultAsync(s => s.Id == student.Id);
            var dbEq = await freshDb1.Equipment.AsNoTracking().SingleOrDefaultAsync(e => e.Id == equip.Id);
            var dbB = await freshDb1.Borrowings.AsNoTracking().SingleOrDefaultAsync(b => b.Id == borrowing!.Id);
            Assert.NotNull(dbSt);
            Assert.NotNull(dbEq);
            Assert.NotNull(dbB);
            Assert.False(dbEq.IsAvailable);
            Assert.Equal(BorrowingStatus.Active, dbB.Status);
        }

        // 3. Return the item via API-12
        var returnResp = await _client.PostAsJsonAsync($"/api/v1/borrowings/{borrowing!.Id}/return", new { });
        Assert.Equal(HttpStatusCode.OK, returnResp.StatusCode);

        // 4. Verify retained history & availability through another brand-new PostgreSQL connection/context
        await using (var freshDb2 = _fixture.CreateFreshDbContext())
        {
            var dbEq = await freshDb2.Equipment.AsNoTracking().SingleAsync(e => e.Id == equip.Id);
            var dbB = await freshDb2.Borrowings.AsNoTracking().SingleAsync(b => b.Id == borrowing.Id);
            Assert.True(dbEq.IsAvailable);
            Assert.Equal(BorrowingStatus.Returned, dbB.Status);
            Assert.Equal(new DateTime(2026, 11, 10), dbB.ReturnedAt!.Value.Date);
        }
    }

    [Fact]
    public async Task DesktopApiClient_SearchBorrowings_WorksAgainstRealHttpPipeline()
    {
        await _fixture.ResetControlledDatasetAsync(_client);

        var desktopClient = new EquipmentBorrowingApiClient(_client);
        var result = await desktopClient.SearchBorrowingsAsync(
            new BorrowingSearchQuery("Ada", BorrowingStatusFilter.Active, BorrowingSortField.DateBorrowed, SortDirection.Ascending));

        Assert.True(result.Success, $"Expected Desktop API client search to succeed, but got: {result.Message}");
        Assert.NotNull(result.Data);
        Assert.Single(result.Data);
        Assert.Equal("EQ-001", result.Data[0].EquipmentIdentifier);
    }

    private static async Task AssertSafeErrorBodyAsync(HttpResponseMessage response)
    {
        var raw = await response.Content.ReadAsStringAsync();
        Assert.False(string.IsNullOrWhiteSpace(raw));
        var err = JsonSerializer.Deserialize<ErrorResponse>(raw, Lab6TestFixture.JsonOptions);
        Assert.NotNull(err);
        Assert.False(string.IsNullOrWhiteSpace(err.Code));
        Assert.False(string.IsNullOrWhiteSpace(err.Message));
        Assert.DoesNotContain("Host=", err.Message);
        Assert.DoesNotContain("Password=", err.Message);
        Assert.DoesNotContain("Npgsql", err.Message);
        Assert.DoesNotContain("at EquipmentBorrowing", err.Message);
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _handler;
        public int CallCount { get; private set; }

        public StubHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            return _handler(request);
        }
    }
}
