using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EquipmentBorrowing.Api.Contracts;
using EquipmentBorrowing.Domain;
using Microsoft.EntityFrameworkCore;

namespace EquipmentBorrowing.Tests;

[Collection("Lab6Postgres")]
public class Lab6UseCaseVerificationTests
{
    private readonly Lab6TestFixture _fixture;
    private readonly HttpClient _client;

    public Lab6UseCaseVerificationTests(Lab6TestFixture fixture)
    {
        _fixture = fixture;
        _client = fixture.CreateClient();
    }

    [Fact]
    public async Task TC6_U01_Catalog_ReturnsExactSeededItems_AndEmptyArrayWhenEmpty()
    {
        await _fixture.ResetControlledDatasetAsync(_client);
        var before = await _fixture.CaptureDatabaseSnapshotAsync();

        var response = await _client.GetAsync("/api/v1/equipment");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var catalog = await response.Content.ReadFromJsonAsync<List<EquipmentDto>>(Lab6TestFixture.JsonOptions);
        Assert.NotNull(catalog);
        Assert.Equal(7, catalog.Count);
        Assert.All(catalog, item => Assert.True(item.Id > 0));

        var byCode = catalog.ToDictionary(e => e.EquipmentCode);
        Assert.Equal("Camera", byCode["EQ-001"].Name);
        Assert.False(byCode["EQ-001"].IsAvailable);
        Assert.Equal("Laptop", byCode["EQ-002"].Name);
        Assert.True(byCode["EQ-002"].IsAvailable);
        Assert.Equal("Projector", byCode["EQ-003"].Name);
        Assert.True(byCode["EQ-003"].IsAvailable);
        Assert.Equal("Tablet", byCode["EQ-004"].Name);
        Assert.False(byCode["EQ-004"].IsAvailable);
        Assert.Equal("Microphone", byCode["EQ-005"].Name);
        Assert.False(byCode["EQ-005"].IsAvailable);
        Assert.Equal("Tripod", byCode["EQ-006"].Name);
        Assert.True(byCode["EQ-006"].IsAvailable);
        Assert.Equal("Speaker", byCode["EQ-007"].Name);
        Assert.True(byCode["EQ-007"].IsAvailable);

        var afterSeedRead = await _fixture.CaptureDatabaseSnapshotAsync();
        Assert.Equal(before, afterSeedRead);

        // Empty catalog check
        await _fixture.ClearAllDataAsync();
        var emptyResponse = await _client.GetAsync("/api/v1/equipment");
        Assert.Equal(HttpStatusCode.OK, emptyResponse.StatusCode);
        var emptyCatalog = await emptyResponse.Content.ReadFromJsonAsync<List<EquipmentDto>>(Lab6TestFixture.JsonOptions);
        Assert.NotNull(emptyCatalog);
        Assert.Empty(emptyCatalog);
    }

    [Fact]
    public async Task TC6_U02_AvailableFiltering_IncludesAvailableOnly_AndReturnsEmptyWhenNoneAvailable()
    {
        await _fixture.ResetControlledDatasetAsync(_client);
        var before = await _fixture.CaptureDatabaseSnapshotAsync();

        var response = await _client.GetAsync("/api/v1/equipment?available=true");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var available = await response.Content.ReadFromJsonAsync<List<EquipmentDto>>(Lab6TestFixture.JsonOptions);
        Assert.NotNull(available);
        var codes = available.Select(e => e.EquipmentCode).OrderBy(c => c).ToList();
        Assert.Equal(new[] { "EQ-002", "EQ-003", "EQ-006", "EQ-007" }, codes);
        Assert.DoesNotContain("EQ-001", codes);
        Assert.DoesNotContain("EQ-004", codes);
        Assert.DoesNotContain("EQ-005", codes);

        var afterRead = await _fixture.CaptureDatabaseSnapshotAsync();
        Assert.Equal(before, afterRead);

        // Repeat with none available
        await using (var db = _fixture.CreateFreshDbContext())
        {
            var all = await db.Equipment.ToListAsync();
            foreach (var item in all)
            {
                if (item.IsAvailable)
                    item.MarkAsBorrowed();
            }
            await db.SaveChangesAsync();
        }

        var noneResponse = await _client.GetAsync("/api/v1/equipment?available=true");
        Assert.Equal(HttpStatusCode.OK, noneResponse.StatusCode);
        var noneAvailable = await noneResponse.Content.ReadFromJsonAsync<List<EquipmentDto>>(Lab6TestFixture.JsonOptions);
        Assert.NotNull(noneAvailable);
        Assert.Empty(noneAvailable);
    }

    [Fact]
    public async Task TC6_U03_SingleBorrowing_CreatesActiveRecord_AndPersistsInFreshDb()
    {
        await _fixture.ResetControlledDatasetAsync(_client);

        var students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", Lab6TestFixture.JsonOptions);
        var equipment = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", Lab6TestFixture.JsonOptions);
        var s4 = students!.Single(s => s.StudentNumber == "ST-400");
        var e2 = equipment!.Single(e => e.EquipmentCode == "EQ-002");

        var createResponse = await _client.PostAsJsonAsync(
            "/api/v1/borrowings",
            new CreateBorrowingRequest(s4.Id, e2.Id, Lab6TestFixture.DateDPlus2),
            Lab6TestFixture.JsonOptions);

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        Assert.NotNull(createResponse.Headers.Location);

        var created = await createResponse.Content.ReadFromJsonAsync<BorrowingDto>(Lab6TestFixture.JsonOptions);
        Assert.NotNull(created);
        Assert.True(created.Id > 0);
        Assert.Equal(s4.Id, created.StudentId);
        Assert.Equal(e2.Id, created.EquipmentId);
        Assert.Equal(Lab6TestFixture.FixedDateD, created.BorrowedDate);
        Assert.Equal(Lab6TestFixture.DateDPlus2, created.ExpectedReturnDate);
        Assert.Null(created.ReturnedDate);
        Assert.Equal("Active", created.Status);

        // Follow Location (API-13)
        var getResponse = await _client.GetAsync(createResponse.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        var fetched = await getResponse.Content.ReadFromJsonAsync<BorrowingDto>(Lab6TestFixture.JsonOptions);
        Assert.NotNull(fetched);
        Assert.Equal(created.Id, fetched.Id);
        Assert.Equal("Active", fetched.Status);

        // Independent fresh PostgreSQL readback
        await using var freshDb = _fixture.CreateFreshDbContext();
        var dbBorrowing = await freshDb.Borrowings.AsNoTracking().SingleOrDefaultAsync(b => b.Id == created.Id);
        var dbEquipment = await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == e2.Id);
        Assert.NotNull(dbBorrowing);
        Assert.Equal(s4.Id, dbBorrowing.StudentId);
        Assert.Equal(e2.Id, dbBorrowing.EquipmentId);
        Assert.Equal(BorrowingStatus.Active, dbBorrowing.Status);
        Assert.False(dbEquipment.IsAvailable);
    }

    [Fact]
    public async Task TC6_U04_ActiveBorrowings_ReturnsExactActiveRecords_ExcludesReturnedE3()
    {
        await _fixture.ResetControlledDatasetAsync(_client);
        var before = await _fixture.CaptureDatabaseSnapshotAsync();

        var response = await _client.GetAsync("/api/v1/borrowings?status=Active");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var active = await response.Content.ReadFromJsonAsync<List<BorrowingDto>>(Lab6TestFixture.JsonOptions);
        Assert.NotNull(active);
        Assert.Equal(3, active.Count);
        Assert.All(active, b => Assert.Equal("Active", b.Status));

        Assert.Contains(active, b => b.EquipmentCode == "EQ-001" && b.StudentNumber == "ST-100");
        Assert.Contains(active, b => b.EquipmentCode == "EQ-004" && b.StudentNumber == "ST-300");
        Assert.Contains(active, b => b.EquipmentCode == "EQ-005" && b.StudentNumber == "ST-300");
        Assert.DoesNotContain(active, b => b.EquipmentCode == "EQ-003");

        var after = await _fixture.CaptureDatabaseSnapshotAsync();
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task TC6_U05_ReturnAndHistory_TransitionsToReturned_RetainsId_RejectsRepeat()
    {
        await _fixture.ResetControlledDatasetAsync(_client);

        var activeList = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?status=Active", Lab6TestFixture.JsonOptions);
        var s1e1 = activeList!.Single(b => b.StudentNumber == "ST-100" && b.EquipmentCode == "EQ-001");

        var returnResponse = await _client.PostAsJsonAsync($"/api/v1/borrowings/{s1e1.Id}/return", new { });
        Assert.Equal(HttpStatusCode.OK, returnResponse.StatusCode);

        var returned = await returnResponse.Content.ReadFromJsonAsync<BorrowingDto>(Lab6TestFixture.JsonOptions);
        Assert.NotNull(returned);
        Assert.Equal(s1e1.Id, returned.Id);
        Assert.Equal("Returned", returned.Status);
        Assert.Equal(Lab6TestFixture.FixedDateD, returned.ReturnedDate);

        // GET API-13
        var fetched = await _client.GetFromJsonAsync<BorrowingDto>($"/api/v1/borrowings/{s1e1.Id}", Lab6TestFixture.JsonOptions);
        Assert.NotNull(fetched);
        Assert.Equal(s1e1.Id, fetched.Id);
        Assert.Equal("Returned", fetched.Status);
        Assert.Equal(Lab6TestFixture.FixedDateD, fetched.ReturnedDate);

        var snapshotAfterReturn = await _fixture.CaptureDatabaseSnapshotAsync();

        // Repeat return -> 409
        var repeatResponse = await _client.PostAsJsonAsync($"/api/v1/borrowings/{s1e1.Id}/return", new { });
        Assert.Equal(HttpStatusCode.Conflict, repeatResponse.StatusCode);

        // Fresh DB verification
        var snapshotAfterRepeat = await _fixture.CaptureDatabaseSnapshotAsync();
        Assert.Equal(snapshotAfterReturn, snapshotAfterRepeat);

        await using var freshDb = _fixture.CreateFreshDbContext();
        var dbBorrowing = await freshDb.Borrowings.AsNoTracking().SingleOrDefaultAsync(b => b.Id == s1e1.Id);
        var dbEquipment = await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == s1e1.EquipmentId);
        Assert.NotNull(dbBorrowing);
        Assert.Equal(BorrowingStatus.Returned, dbBorrowing.Status);
        Assert.Equal(new DateTime(2026, 11, 10), dbBorrowing.ReturnedAt!.Value.Date);
        Assert.True(dbEquipment.IsAvailable);
    }

    [Fact]
    public async Task TC6_U06_AtomicMultiItemSuccess_PersistsBothBorrowingsAndItemStates()
    {
        await _fixture.ResetControlledDatasetAsync(_client);

        var students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", Lab6TestFixture.JsonOptions);
        var equipment = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", Lab6TestFixture.JsonOptions);
        var s4 = students!.Single(s => s.StudentNumber == "ST-400");
        var e2 = equipment!.Single(e => e.EquipmentCode == "EQ-002");
        var e6 = equipment!.Single(e => e.EquipmentCode == "EQ-006");

        var checkoutResponse = await _client.PostAsJsonAsync(
            "/api/v1/checkout-requests",
            new CheckoutRequest(s4.Id, new List<int> { e2.Id, e6.Id }, Lab6TestFixture.DateDPlus2),
            Lab6TestFixture.JsonOptions);

        Assert.Equal(HttpStatusCode.Created, checkoutResponse.StatusCode);
        var body = await checkoutResponse.Content.ReadFromJsonAsync<CheckoutResponse>(Lab6TestFixture.JsonOptions);
        Assert.NotNull(body);
        Assert.Equal(2, body.Borrowings.Count);
        Assert.All(body.Borrowings, b =>
        {
            Assert.True(b.Id > 0);
            Assert.Equal(s4.Id, b.StudentId);
            Assert.Equal("Active", b.Status);
            Assert.Equal(Lab6TestFixture.DateDPlus2, b.ExpectedReturnDate);
        });

        var createdIds = body.Borrowings.Select(b => b.Id).Distinct().ToList();
        Assert.Equal(2, createdIds.Count);

        // Independent fresh PostgreSQL readback
        await using var freshDb = _fixture.CreateFreshDbContext();
        var dbRows = await freshDb.Borrowings.AsNoTracking()
            .Where(b => createdIds.Contains(b.Id))
            .ToListAsync();
        Assert.Equal(2, dbRows.Count);
        Assert.All(dbRows, r => Assert.Equal(BorrowingStatus.Active, r.Status));

        var dbE2 = await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == e2.Id);
        var dbE6 = await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == e6.Id);
        Assert.False(dbE2.IsAvailable);
        Assert.False(dbE6.IsAvailable);
    }

    [Fact]
    public async Task TC6_U07_StudentHistory_ReturnsAssociationsDatesStatus_EmptyAnd404()
    {
        await _fixture.ResetControlledDatasetAsync(_client);
        var before = await _fixture.CaptureDatabaseSnapshotAsync();

        var students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", Lab6TestFixture.JsonOptions);
        var s1 = students!.Single(s => s.StudentNumber == "ST-100");
        var s4 = students!.Single(s => s.StudentNumber == "ST-400");

        // S1 history: active E1 + returned E3
        var s1Resp = await _client.GetAsync($"/api/v1/students/{s1.Id}/borrowings");
        Assert.Equal(HttpStatusCode.OK, s1Resp.StatusCode);
        var s1Hist = await s1Resp.Content.ReadFromJsonAsync<List<BorrowingDto>>(Lab6TestFixture.JsonOptions);
        Assert.NotNull(s1Hist);
        Assert.Equal(2, s1Hist.Count);
        Assert.All(s1Hist, b => Assert.Equal(s1.Id, b.StudentId));
        Assert.Contains(s1Hist, b => b.EquipmentCode == "EQ-001" && b.Status == "Active" && b.ReturnedDate is null);
        Assert.Contains(s1Hist, b => b.EquipmentCode == "EQ-003" && b.Status == "Returned" && b.ReturnedDate == Lab6TestFixture.DateDMinus2);

        // S4 history: []
        var s4Resp = await _client.GetAsync($"/api/v1/students/{s4.Id}/borrowings");
        Assert.Equal(HttpStatusCode.OK, s4Resp.StatusCode);
        var s4Hist = await s4Resp.Content.ReadFromJsonAsync<List<BorrowingDto>>(Lab6TestFixture.JsonOptions);
        Assert.NotNull(s4Hist);
        Assert.Empty(s4Hist);

        // Missing student -> 404
        var missingResp = await _client.GetAsync("/api/v1/students/999999/borrowings");
        Assert.Equal(HttpStatusCode.NotFound, missingResp.StatusCode);

        var after = await _fixture.CaptureDatabaseSnapshotAsync();
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task TC6_U08_EquipmentHistory_ReturnsRelationships_EmptyAnd404()
    {
        await _fixture.ResetControlledDatasetAsync(_client);
        var before = await _fixture.CaptureDatabaseSnapshotAsync();

        var equipment = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", Lab6TestFixture.JsonOptions);
        var e1 = equipment!.Single(e => e.EquipmentCode == "EQ-001");
        var e2 = equipment!.Single(e => e.EquipmentCode == "EQ-002");
        var e3 = equipment!.Single(e => e.EquipmentCode == "EQ-003");

        // E1 active S1
        var e1Hist = await _client.GetFromJsonAsync<List<BorrowingDto>>($"/api/v1/equipment/{e1.Id}/borrowings", Lab6TestFixture.JsonOptions);
        Assert.NotNull(e1Hist);
        Assert.Single(e1Hist);
        Assert.Equal("ST-100", e1Hist[0].StudentNumber);
        Assert.Equal("Active", e1Hist[0].Status);

        // E3 returned S1
        var e3Hist = await _client.GetFromJsonAsync<List<BorrowingDto>>($"/api/v1/equipment/{e3.Id}/borrowings", Lab6TestFixture.JsonOptions);
        Assert.NotNull(e3Hist);
        Assert.Single(e3Hist);
        Assert.Equal("ST-100", e3Hist[0].StudentNumber);
        Assert.Equal("Returned", e3Hist[0].Status);
        Assert.Equal(Lab6TestFixture.DateDMinus2, e3Hist[0].ReturnedDate);

        // E2 empty []
        var e2Hist = await _client.GetFromJsonAsync<List<BorrowingDto>>($"/api/v1/equipment/{e2.Id}/borrowings", Lab6TestFixture.JsonOptions);
        Assert.NotNull(e2Hist);
        Assert.Empty(e2Hist);

        // Missing item -> 404
        var missingResp = await _client.GetAsync("/api/v1/equipment/999999/borrowings");
        Assert.Equal(HttpStatusCode.NotFound, missingResp.StatusCode);

        var after = await _fixture.CaptureDatabaseSnapshotAsync();
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task TC6_U09_SearchAndOrdering_VerifiesPartialMatchesFiltersSortsAndTieBreak()
    {
        await _fixture.ResetControlledDatasetAsync(_client);
        var before = await _fixture.CaptureDatabaseSnapshotAsync();

        // Search each field (trimmed, case-insensitive partial)
        var byStudentName = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?search=%20aDa%20", Lab6TestFixture.JsonOptions);
        Assert.Equal(2, byStudentName!.Count);
        Assert.All(byStudentName, b => Assert.Equal("Ada Cruz", b.StudentName));

        var byStudentNumber = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?search=st-300", Lab6TestFixture.JsonOptions);
        Assert.Equal(2, byStudentNumber!.Count);
        Assert.All(byStudentNumber, b => Assert.Equal("ST-300", b.StudentNumber));

        var byEquipName = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?search=cAmErA", Lab6TestFixture.JsonOptions);
        Assert.NotNull(byEquipName);
        Assert.Single(byEquipName);
        Assert.Equal("EQ-001", byEquipName[0].EquipmentCode);

        // Status filters
        var all = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?status=All", Lab6TestFixture.JsonOptions);
        Assert.Equal(4, all!.Count);
        var active = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?status=Active", Lab6TestFixture.JsonOptions);
        Assert.Equal(3, active!.Count);
        var returned = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?status=Returned", Lab6TestFixture.JsonOptions);
        Assert.Single(returned!);

        // Sort borrowedDate asc & desc + equal-date tie-break (E4 and E5 share 2026-11-03)
        var borrowedAsc = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?sort=borrowedDate&direction=asc", Lab6TestFixture.JsonOptions);
        Assert.NotNull(borrowedAsc);
        Assert.Equal(new[] { "2026-11-01", "2026-11-02", "2026-11-03", "2026-11-03" }, borrowedAsc.Select(b => b.BorrowedDate));
        Assert.True(borrowedAsc[2].Id < borrowedAsc[3].Id);

        var borrowedDesc = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?sort=borrowedDate&direction=desc", Lab6TestFixture.JsonOptions);
        Assert.NotNull(borrowedDesc);
        Assert.Equal(new[] { "2026-11-03", "2026-11-03", "2026-11-02", "2026-11-01" }, borrowedDesc.Select(b => b.BorrowedDate));
        Assert.True(borrowedDesc[0].Id < borrowedDesc[1].Id);

        // Sort expectedReturnDate asc & desc (E3, E4, E5 share 2026-11-12)
        var expectedAsc = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?sort=expectedReturnDate&direction=asc", Lab6TestFixture.JsonOptions);
        Assert.Equal("2026-11-09", expectedAsc![0].ExpectedReturnDate);
        Assert.True(expectedAsc[1].Id < expectedAsc[2].Id && expectedAsc[2].Id < expectedAsc[3].Id);

        var expectedDesc = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?sort=expectedReturnDate&direction=desc", Lab6TestFixture.JsonOptions);
        Assert.Equal("2026-11-09", expectedDesc![3].ExpectedReturnDate);
        Assert.True(expectedDesc[0].Id < expectedDesc[1].Id && expectedDesc[1].Id < expectedDesc[2].Id);

        // Combined filter
        var combined = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?search=Ada&status=Active", Lab6TestFixture.JsonOptions);
        Assert.NotNull(combined);
        Assert.Single(combined);
        Assert.Equal("EQ-001", combined[0].EquipmentCode);

        // Reset (default: All, borrowedDate, asc)
        var reset = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings", Lab6TestFixture.JsonOptions);
        Assert.Equal(borrowedAsc.Select(b => b.Id), reset!.Select(b => b.Id));

        // No matches -> []
        var noMatch = await _client.GetFromJsonAsync<List<BorrowingDto>>("/api/v1/borrowings?search=NoSuchRecordXYZ", Lab6TestFixture.JsonOptions);
        Assert.Empty(noMatch!);

        var after = await _fixture.CaptureDatabaseSnapshotAsync();
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task TC6_U12_RegisterStudent_PersistsWithDefaultEligible_AndReturnsLocation()
    {
        await _fixture.ResetControlledDatasetAsync(_client);

        var createResp = await _client.PostAsJsonAsync(
            "/api/v1/students",
            new RegisterStudentRequest("ST-500", "Elena Cruz", "elena@campus.edu"),
            Lab6TestFixture.JsonOptions);

        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        Assert.NotNull(createResp.Headers.Location);

        var created = await createResp.Content.ReadFromJsonAsync<StudentDto>(Lab6TestFixture.JsonOptions);
        Assert.NotNull(created);
        Assert.True(created.Id > 0);
        Assert.Equal("ST-500", created.StudentNumber);
        Assert.Equal("Elena Cruz", created.FullName);
        Assert.Equal("elena@campus.edu", created.Contact);
        Assert.True(created.IsEligible);

        // Follow Location (API-03)
        var getResp = await _client.GetAsync(createResp.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
        var fetched = await getResp.Content.ReadFromJsonAsync<StudentDto>(Lab6TestFixture.JsonOptions);
        Assert.Equal(created.Id, fetched!.Id);

        // Fresh DB check
        await using var freshDb = _fixture.CreateFreshDbContext();
        var dbStudent = await freshDb.Students.AsNoTracking().SingleOrDefaultAsync(s => s.Id == created.Id);
        Assert.NotNull(dbStudent);
        Assert.Equal("ST-500", dbStudent.StudentNumber);
        Assert.True(dbStudent.IsAllowedToBorrow);
    }

    [Fact]
    public async Task TC6_U13_UpdateStudent_SearchesUpdatesAndPreservesBorrowingForeignKeys()
    {
        await _fixture.ResetControlledDatasetAsync(_client);

        // API-02 matching and non-matching search
        var matchSearch = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students?search=ST-100", Lab6TestFixture.JsonOptions);
        Assert.NotNull(matchSearch);
        Assert.Contains(matchSearch, s => s.StudentNumber == "ST-100");

        var emptySearch = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students?search=ZZZ-NO-MATCH", Lab6TestFixture.JsonOptions);
        Assert.NotNull(emptySearch);
        Assert.Empty(emptySearch);

        var s1 = matchSearch.Single(s => s.StudentNumber == "ST-100");
        var getS1 = await _client.GetFromJsonAsync<StudentDto>($"/api/v1/students/{s1.Id}", Lab6TestFixture.JsonOptions);
        Assert.Equal(s1.Id, getS1!.Id);

        var beforeHistory = await _client.GetFromJsonAsync<List<BorrowingDto>>($"/api/v1/students/{s1.Id}/borrowings", Lab6TestFixture.JsonOptions);
        var beforeBorrowingIds = beforeHistory!.Select(b => b.Id).OrderBy(id => id).ToList();

        // PUT updated name/contact
        var putResp = await _client.PutAsJsonAsync(
            $"/api/v1/students/{s1.Id}",
            new UpdateStudentRequest("ST-100", "Ada Cruz-Reyes", "ada.new@campus.edu"),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);
        var updated = await putResp.Content.ReadFromJsonAsync<StudentDto>(Lab6TestFixture.JsonOptions);
        Assert.Equal(s1.Id, updated!.Id);
        Assert.Equal("Ada Cruz-Reyes", updated.FullName);
        Assert.Equal("ada.new@campus.edu", updated.Contact);

        // GET history preserved
        var afterHistory = await _client.GetFromJsonAsync<List<BorrowingDto>>($"/api/v1/students/{s1.Id}/borrowings", Lab6TestFixture.JsonOptions);
        Assert.Equal(beforeBorrowingIds, afterHistory!.Select(b => b.Id).OrderBy(id => id).ToList());

        // Fresh DB check
        await using var freshDb = _fixture.CreateFreshDbContext();
        var dbStudent = await freshDb.Students.AsNoTracking().SingleAsync(s => s.Id == s1.Id);
        Assert.Equal("Ada Cruz-Reyes", dbStudent.Name);
        Assert.Equal("ada.new@campus.edu", dbStudent.Contact);
        var dbBorrowings = await freshDb.Borrowings.AsNoTracking().Where(b => b.StudentId == s1.Id).ToListAsync();
        Assert.Equal(2, dbBorrowings.Count);
        Assert.Contains(dbBorrowings, b => b.Status == BorrowingStatus.Active);
        Assert.Contains(dbBorrowings, b => b.Status == BorrowingStatus.Returned);
    }

    [Fact]
    public async Task TC6_U14_EligibilityTransitions_RestrictBlocksNewLoan_AllowsReturn_PermitReenables()
    {
        await _fixture.ResetControlledDatasetAsync(_client);

        var students = await _client.GetFromJsonAsync<List<StudentDto>>("/api/v1/students", Lab6TestFixture.JsonOptions);
        var equipment = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", Lab6TestFixture.JsonOptions);
        var s1 = students!.Single(s => s.StudentNumber == "ST-100");
        var e2 = equipment!.Single(e => e.EquipmentCode == "EQ-002");

        // 1. Restrict S1 -> 200
        var restrictResp = await _client.PatchAsJsonAsync(
            $"/api/v1/students/{s1.Id}/eligibility",
            new UpdateEligibilityRequest(false),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, restrictResp.StatusCode);

        // 2. Attempt E2 issue -> 409
        var blockedIssue = await _client.PostAsJsonAsync(
            "/api/v1/borrowings",
            new CreateBorrowingRequest(s1.Id, e2.Id, Lab6TestFixture.DateDPlus2),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, blockedIssue.StatusCode);

        // 3. Return E1 while restricted -> 200
        var s1History = await _client.GetFromJsonAsync<List<BorrowingDto>>($"/api/v1/students/{s1.Id}/borrowings", Lab6TestFixture.JsonOptions);
        var activeE1 = s1History!.Single(b => b.Status == "Active" && b.EquipmentCode == "EQ-001");
        var returnResp = await _client.PostAsJsonAsync($"/api/v1/borrowings/{activeE1.Id}/return", new { });
        Assert.Equal(HttpStatusCode.OK, returnResp.StatusCode);

        // 4. Permit S1 -> 200
        var permitResp = await _client.PatchAsJsonAsync(
            $"/api/v1/students/{s1.Id}/eligibility",
            new UpdateEligibilityRequest(true),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, permitResp.StatusCode);

        // 5. Issue E2 -> 201
        var issueResp = await _client.PostAsJsonAsync(
            "/api/v1/borrowings",
            new CreateBorrowingRequest(s1.Id, e2.Id, Lab6TestFixture.DateDPlus2),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, issueResp.StatusCode);

        // Fresh DB verification
        await using var freshDb = _fixture.CreateFreshDbContext();
        var dbHistory = await freshDb.Borrowings.AsNoTracking().Where(b => b.StudentId == s1.Id).ToListAsync();
        Assert.Equal(3, dbHistory.Count); // E1 returned, E3 returned, E2 active
        Assert.Equal(2, dbHistory.Count(b => b.Status == BorrowingStatus.Returned));
        Assert.Equal(1, dbHistory.Count(b => b.Status == BorrowingStatus.Active));
    }

    [Fact]
    public async Task TC6_U15_RegisterEquipment_PersistsAvailable_AndRejectsDuplicate()
    {
        await _fixture.ResetControlledDatasetAsync(_client);

        var createResp = await _client.PostAsJsonAsync(
            "/api/v1/equipment",
            new RegisterEquipmentRequest("EQ-008", "Oscilloscope", "Digital 2-channel"),
            Lab6TestFixture.JsonOptions);

        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        Assert.NotNull(createResp.Headers.Location);
        var created = await createResp.Content.ReadFromJsonAsync<EquipmentDto>(Lab6TestFixture.JsonOptions);
        Assert.NotNull(created);
        Assert.True(created.Id > 0);
        Assert.True(created.IsAvailable);

        var getResp = await _client.GetAsync(createResp.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);

        // Duplicate EQ-001 -> 409
        var dupResp = await _client.PostAsJsonAsync(
            "/api/v1/equipment",
            new RegisterEquipmentRequest("EQ-001", "Duplicate Camera", null),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, dupResp.StatusCode);

        // Fresh DB check
        await using var freshDb = _fixture.CreateFreshDbContext();
        Assert.Equal(8, await freshDb.Equipment.AsNoTracking().CountAsync());
        var dbNew = await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == created.Id);
        Assert.True(dbNew.IsAvailable);
    }

    [Fact]
    public async Task TC6_U16_UpdateEquipment_PreservesUnavailableStateAndHistory()
    {
        await _fixture.ResetControlledDatasetAsync(_client);

        var equipment = await _client.GetFromJsonAsync<List<EquipmentDto>>("/api/v1/equipment", Lab6TestFixture.JsonOptions);
        var e1 = equipment!.Single(e => e.EquipmentCode == "EQ-001");

        var putResp = await _client.PutAsJsonAsync(
            $"/api/v1/equipment/{e1.Id}",
            new UpdateEquipmentRequest("EQ-001", "Camera DSLR Pro", "Full-frame kit"),
            Lab6TestFixture.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);
        var updated = await putResp.Content.ReadFromJsonAsync<EquipmentDto>(Lab6TestFixture.JsonOptions);
        Assert.Equal(e1.Id, updated!.Id);
        Assert.Equal("Camera DSLR Pro", updated.Name);
        Assert.False(updated.IsAvailable);

        var hist = await _client.GetFromJsonAsync<List<BorrowingDto>>($"/api/v1/equipment/{e1.Id}/borrowings", Lab6TestFixture.JsonOptions);
        Assert.NotNull(hist);
        Assert.Single(hist);
        Assert.Equal("Active", hist[0].Status);

        // Fresh DB verification
        await using var freshDb = _fixture.CreateFreshDbContext();
        var dbE1 = await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == e1.Id);
        Assert.Equal("Camera DSLR Pro", dbE1.Name);
        Assert.False(dbE1.IsAvailable);
        Assert.Equal(1, await freshDb.Borrowings.AsNoTracking().CountAsync(b => b.EquipmentId == e1.Id && b.Status == BorrowingStatus.Active));
    }

    [Fact]
    public async Task OpenApiDocument_DescribesAllSixteenPublishedEndpoints()
    {
        var resp = await _client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var json = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        var paths = doc.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty("/api/v1/equipment", out var eqRoot));
        Assert.True(eqRoot.TryGetProperty("get", out _));   // API-01
        Assert.True(eqRoot.TryGetProperty("post", out _));  // API-08

        Assert.True(paths.TryGetProperty("/api/v1/equipment/{id}", out var eqById));
        Assert.True(eqById.TryGetProperty("get", out _));   // API-07
        Assert.True(eqById.TryGetProperty("put", out _));   // API-09

        Assert.True(paths.TryGetProperty("/api/v1/equipment/{id}/borrowings", out var eqHist));
        Assert.True(eqHist.TryGetProperty("get", out _));   // API-16

        Assert.True(paths.TryGetProperty("/api/v1/students", out var stRoot));
        Assert.True(stRoot.TryGetProperty("get", out _));   // API-02
        Assert.True(stRoot.TryGetProperty("post", out _));  // API-04

        Assert.True(paths.TryGetProperty("/api/v1/students/{id}", out var stById));
        Assert.True(stById.TryGetProperty("get", out _));   // API-03
        Assert.True(stById.TryGetProperty("put", out _));   // API-05

        Assert.True(paths.TryGetProperty("/api/v1/students/{id}/eligibility", out var stElig));
        Assert.True(stElig.TryGetProperty("patch", out _)); // API-06

        Assert.True(paths.TryGetProperty("/api/v1/students/{id}/borrowings", out var stHist));
        Assert.True(stHist.TryGetProperty("get", out _));   // API-15

        Assert.True(paths.TryGetProperty("/api/v1/borrowings", out var bRoot));
        Assert.True(bRoot.TryGetProperty("post", out _));   // API-10
        Assert.True(bRoot.TryGetProperty("get", out _));    // API-14

        Assert.True(paths.TryGetProperty("/api/v1/borrowings/{id}", out var bById));
        Assert.True(bById.TryGetProperty("get", out _));    // API-13

        Assert.True(paths.TryGetProperty("/api/v1/borrowings/{id}/return", out var bReturn));
        Assert.True(bReturn.TryGetProperty("post", out _)); // API-12

        Assert.True(paths.TryGetProperty("/api/v1/checkout-requests", out var coRoot));
        Assert.True(coRoot.TryGetProperty("post", out _));  // API-11
    }
}
