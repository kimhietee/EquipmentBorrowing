# Laboratory Activity 6: Automated Verification and Regression Testing Documentation

**Student (Solo):** Tee, Kim Hie F. (`2024302101`)  
**Repository:** `https://github.com/kimhietee/EquipmentBorrowing`  
**Solution:** `EquipmentBorrowing.slnx`  
**Baseline Submission:** Tag `lab5-submitted` (Commit `c9a1a47`)  
**Final Activity 6 Submission:** Tag `lab6-submitted`  

---

## 1. Implementation Baseline Record

| Field | Student Entry |
|---|---|
| **Authentic Lab 5 submitted commit, existing `lab5-submitted` tag, or verifiable snapshot** | Commit `c9a1a47` (`test(acceptance): implement T01-T08 test suite and add Activity 5 documentation`), tagged `lab5-submitted` on `origin/master`. |
| **How the baseline was verified; missing history or limitations** | Verified via `git log`, `git ls-remote --tags origin`, and `dotnet test` (19/19 tests passing at `c9a1a47`). Full continuous Git history from Lab 1 through Lab 5 is preserved with no missing history. |
| **Final Lab 6 commit and `lab6-submitted` tag** | Commit history: `d13cb39` (fixture + `TC6-U01`–`U16`), `eef1bed` (`TC6-E01`–`E08` exposing `DEF-01` & `DEF-02`), `c8bf12d` (fixes + 45/45 green regression), followed by documentation commit tagged `lab6-submitted`. |
| **Test project(s), isolated PostgreSQL setup, fixture/reset and D** | Test project: `tests/EquipmentBorrowing.Tests/EquipmentBorrowing.Tests.csproj` (xUnit + `Microsoft.AspNetCore.Mvc.Testing`). Isolated disposable PostgreSQL database: `equipment_borrowing_lab6` (created/migrated on fixture startup, dropped on dispose; never touches `equipment_borrowing`). Deterministic clock `D = 2026-11-10` (`BenchmarkClockDate`). Each test resets independently via `POST /api/v1/testing/reset` inside `[Collection("Lab6Postgres")]` (`DisableParallelization = true`). |
| **Significant refactoring and reproducible execution instructions** | Fixed two genuine Desktop HTTP client defects (`DEF-01` in `SearchBorrowingsAsync` query-string mapping; `DEF-02` adding `IsUnknownOutcome` handling on mutating HTTP calls in `EquipmentBorrowingApiClient`). Reproducible execution: configure PostgreSQL credentials in .NET User Secrets (`79c0898e-6498-434e-b445-f26d621c2941`) or `ConnectionStrings__Default`, then run `dotnet test`. |

---

## 2. Requirements Traceability Matrix

| UC | BR | API | TC6 | Actual Test Implementation | Execution Result | Evidence |
|---|---|---|---|---|---|---|
| **UC-01** | BR-05–07, 10, 19 | API-01 | U01, E07 | `Lab6UseCaseVerificationTests.TC6_U01_Catalog_ReturnsExactSeededItems_AndEmptyArrayWhenEmpty`; `Lab6EdgeCaseAndIntegrityTests.TC6_E07a_*`, `TC6_E07b_*` | **Passed** | 200 exact 7 seeded items + empty `[]`; unchanged DB snapshot; HTTP double transport & safe 500 verified (`dotnet test` 45/45). |
| **UC-02** | BR-10, 19 | API-01 | U02 | `Lab6UseCaseVerificationTests.TC6_U02_AvailableFiltering_IncludesAvailableOnly_AndReturnsEmptyWhenNoneAvailable` | **Passed** | `available=true` returns `EQ-002/003/006/007` only (excludes `EQ-001/004/005`), then `[]` when none available; unchanged DB snapshot. |
| **UC-03** | BR-08–11, 14–16, 19 | API-10, 13 | U03, E02, E03, E05, E07, E08 | `TC6_U03_*`, `TC6_E02_*`, `TC6_E03_*`, `TC6_E05_*`, `TC6_E07c_*`, `TC6_E08_*` | **Passed** | 201 + `Location`, 200 GET, fresh PostgreSQL readback, exact 3-item limit, stale 409 + PG `23505`, unknown outcome after fix `c8bf12d`, fresh-connection + process restart. |
| **UC-04** | BR-14, 19 | API-14 | U04, U09 | `Lab6UseCaseVerificationTests.TC6_U04_ActiveBorrowings_*`, `TC6_U09_SearchAndOrdering_*` | **Passed** | `status=Active` returns `EQ-001` (`ST-100`), `EQ-004`/`EQ-005` (`ST-300`), excludes returned `EQ-003`; DB unchanged. |
| **UC-05** | BR-10, 13–14, 19 | API-12, 13 | U05, U14, E08 | `TC6_U05_ReturnAndHistory_*`, `TC6_U14_EligibilityTransitions_*`, `TC6_E08_*` | **Passed** | 200 `Returned` dated `2026-11-10`, original ID retained, repeat return 409, fresh DB shows `E1.IsAvailable == true`. |
| **UC-06** | BR-08–12, 14–16, 19 | API-11 | U06, E02–E05, E07 | `TC6_U06_AtomicMultiItemSuccess_*`, `TC6_E02_*`, `TC6_E03_*`, `TC6_E04_*`, `TC6_E05_*`, `TC6_E07c_*` | **Passed** | 201 two borrowings + fresh DB read; exact-3 vs over-limit 409; in-transaction fault after write rolled back with identical fresh DB snapshot. |
| **UC-07** | BR-14, 19 | API-03, 15 | U07 | `Lab6UseCaseVerificationTests.TC6_U07_StudentHistory_*` | **Passed** | S1 returns active `EQ-001` + returned `EQ-003` (`2026-11-08`); S4 returns `[]`; missing `999999` returns 404; DB unchanged. |
| **UC-08** | BR-14, 19 | API-07, 16 | U08, U16 | `Lab6UseCaseVerificationTests.TC6_U08_EquipmentHistory_*`, `TC6_U16_*` | **Passed** | E1 active S1, E3 returned S1, E2 `[]`, missing `999999` 404; DB unchanged. |
| **UC-09** | BR-17, 19 | API-14 | U09, E03 | `Lab6UseCaseVerificationTests.TC6_U09_SearchAndOrdering_*`, `TC6_E03_*`, `DesktopApiClient_SearchBorrowings_WorksAgainstRealHttpPipeline` | **Passed** | Partial mixed-case matches, all status filters, both sort fields/directions, stable ID tie-break on equal dates, reset, `[]` on no match, 400 on invalid status; `DEF-01` fixed in `c8bf12d`. |
| **UC-12** | BR-01–02, 16, 19 | API-03, 04 | U12, E01, E08 | `TC6_U12_RegisterStudent_*`, `TC6_E01_*`, `TC6_E08_*` | **Passed** | 201 `ST-500` with `Location` and `isEligible=true`, GET 200, fresh DB row; duplicate variant 409 + direct PG `23505` rejection. |
| **UC-13** | BR-01–03, 14, 16, 19 | API-02, 03, 05, 15 | U13, E01, E06 | `TC6_U13_UpdateStudent_*`, `TC6_E01_*`, `TC6_E06_*` | **Passed** | API-02 search match & `[]`; PUT updated fields; null clears contact; fresh DB confirms same ID and unchanged active/returned borrowing FKs. |
| **UC-14** | BR-04, 08, 13–14, 19 | API-06, 10, 12 | U14 | `Lab6UseCaseVerificationTests.TC6_U14_EligibilityTransitions_*` | **Passed** | Restrict S1 (200) -> E2 issue blocked (409) -> E1 return succeeds (200) -> permit S1 (200) -> E2 issue succeeds (201); fresh DB history verified. |
| **UC-15** | BR-05–06, 10, 16, 19 | API-07, 08 | U15, E01, E08 | `TC6_U15_RegisterEquipment_*`, `TC6_E01_*`, `TC6_E08_*` | **Passed** | 201 `EQ-008` with `Location` and `isAvailable=true`; duplicate `EQ-001` 409 + direct PG `23505` rejection. |
| **UC-16** | BR-05–07, 10, 14, 16, 19 | API-07, 09, 16 | U16, E01, E06 | `TC6_U16_UpdateEquipment_*`, `TC6_E01_*`, `TC6_E06_*` | **Passed** | 200 descriptive update; null clears description; `isAvailable` edit rejected 400; fresh DB preserves `IsAvailable=false` and active history. |

---

## 3. API Contract HTTP Pipeline Coverage (`API-01`–`API-16`)

| API Contract | Automated Scenario(s) | Actual HTTP Test / Result / Evidence |
|---|---|---|
| `API-01` | U01, U02 | `TC6_U01`, `TC6_U02`, `OpenApiDocument_DescribesAllSixteenPublishedEndpoints` — **Passed** |
| `API-02` | U13 | `TC6_U13` (`GET /api/v1/students?search=ST-100` and non-match `[]`) — **Passed** |
| `API-03` | U07, U12, U13 | `TC6_U12`, `TC6_U13`, `TC6_E03` (404 missing) — **Passed** |
| `API-04` | U12, E01 | `TC6_U12` (201 + Location), `TC6_E01` (409), `TC6_E03` (400 bad JSON) — **Passed** |
| `API-05` | U13, E01, E06 | `TC6_U13` (200), `TC6_E01` (409), `TC6_E06` (null clear + 400 blank) — **Passed** |
| `API-06` | U14 | `TC6_U14` (`PATCH /api/v1/students/{id}/eligibility` false -> true) — **Passed** |
| `API-07` | U08, U15, U16 | `TC6_U15` (GET Location), `TC6_U16`, `TC6_E08` — **Passed** |
| `API-08` | U15, E01 | `TC6_U15` (201 + Location), `TC6_E01` (409 variant) — **Passed** |
| `API-09` | U16, E01, E06 | `TC6_U16` (200), `TC6_E01` (409), `TC6_E06` (null clear + 400 protected `isAvailable`) — **Passed** |
| `API-10` | U03, U14, E02, E03, E05, E07, E08 | `TC6_U03`, `TC6_U14`, `TC6_E02`, `TC6_E03`, `TC6_E05`, `TC6_E07c`, `TC6_E08` — **Passed** |
| `API-11` | U06, E02–E05, E07 | `TC6_U06`, `TC6_E02`, `TC6_E03`, `TC6_E04`, `TC6_E05` — **Passed** |
| `API-12` | U05, U14, E08 | `TC6_U05` (200 + 409 repeat), `TC6_U14`, `TC6_E08` — **Passed** |
| `API-13` | U03, U05, E08 | `TC6_U03` (GET Location), `TC6_U05` (GET Returned), `TC6_E08` — **Passed** |
| `API-14` | U04, U09, E03 | `TC6_U04`, `TC6_U09`, `TC6_E03`, `DesktopApiClient_SearchBorrowings_*` — **Passed** |
| `API-15` | U07, U13 | `TC6_U07` (200 + `[]` + 404), `TC6_U13` — **Passed** |
| `API-16` | U08, U16 | `TC6_U08` (200 + `[]` + 404), `TC6_U16` — **Passed** |

---

## 4. Test Execution Record

Executed via `dotnet test` on **2026-11-27** (.NET 10, PostgreSQL 18, disposable `equipment_borrowing_lab6`, `D = 2026-11-10`). Total automated test run: **45 Passed, 0 Failed, 0 Skipped**.

| Test Case ID | Actual Test Implementation / Manual Method | Expected Result | Observed Result | Execution Status | Defect Reference | Correction | Retest Result | Evidence Location |
|---|---|---|---|---|---|---|---|---|
| `TC6-U01` | `Lab6UseCaseVerificationTests.TC6_U01_*` | 200 exact 7 items, then `[]`; no DB change | Matched exact 7 items & `[]`; DB snapshot identical | **Passed** | None | N/A | N/A | `Lab6UseCaseVerificationTests.cs` |
| `TC6-U02` | `Lab6UseCaseVerificationTests.TC6_U02_*` | 200 `E2/E3/E6/E7` only, then `[]` | Excluded `E1/E4/E5`, then `[]` | **Passed** | None | N/A | N/A | `Lab6UseCaseVerificationTests.cs` |
| `TC6-U03` | `Lab6UseCaseVerificationTests.TC6_U03_*` | 201 + Location, 200 GET, fresh DB active & E2 unavailable | All HTTP + fresh DB assertions passed | **Passed** | None | N/A | N/A | `Lab6UseCaseVerificationTests.cs` |
| `TC6-U04` | `Lab6UseCaseVerificationTests.TC6_U04_*` | 200 `E1/E4/E5` with students, excludes `E3` | Exact 3 active rows returned; DB unchanged | **Passed** | None | N/A | N/A | `Lab6UseCaseVerificationTests.cs` |
| `TC6-U05` | `Lab6UseCaseVerificationTests.TC6_U05_*` | 200 Returned dated `2026-11-10`, repeat 409, E1 available | Returned record retained with same ID; repeat 409 | **Passed** | None | N/A | N/A | `Lab6UseCaseVerificationTests.cs` |
| `TC6-U06` | `Lab6UseCaseVerificationTests.TC6_U06_*` | 201 two borrowings; both unavailable in fresh DB | Both active rows + unavailable flags verified fresh | **Passed** | None | N/A | N/A | `Lab6UseCaseVerificationTests.cs` |
| `TC6-U07` | `Lab6UseCaseVerificationTests.TC6_U07_*` | 200 S1 (E1+E3), S4 `[]`, missing 404 | Exact histories + 404; DB unchanged | **Passed** | None | N/A | N/A | `Lab6UseCaseVerificationTests.cs` |
| `TC6-U08` | `Lab6UseCaseVerificationTests.TC6_U08_*` | 200 E1/E3, E2 `[]`, missing 404 | Exact relationships + 404; DB unchanged | **Passed** | None | N/A | N/A | `Lab6UseCaseVerificationTests.cs` |
| `TC6-U09` | `TC6_U09_*` + `DesktopApiClient_SearchBorrowings_*` | 200 partial matches, filters, sorts, stable ID tie-break | API passed; Desktop client failed (`DEF-01`), then passed after fix | **Passed** | `DEF-01` | Mapped enum to `asc`/`desc` & `borrowedDate`/`expectedReturnDate` (`c8bf12d`) | **Passed** | `Lab6UseCaseVerificationTests.cs`, `Lab6EdgeCaseAndIntegrityTests.cs` |
| `TC6-U12` | `Lab6UseCaseVerificationTests.TC6_U12_*` | 201 + Location + `isEligible=true`, fresh DB row | Student persisted & retrievable via Location | **Passed** | None | N/A | N/A | `Lab6UseCaseVerificationTests.cs` |
| `TC6-U13` | `Lab6UseCaseVerificationTests.TC6_U13_*` | 200 search match & `[]`, PUT update, preserved FKs | Updated name/contact; FKs unchanged in fresh DB | **Passed** | None | N/A | N/A | `Lab6UseCaseVerificationTests.cs` |
| `TC6-U14` | `Lab6UseCaseVerificationTests.TC6_U14_*` | 200 restrict, 409 issue, 200 return/permit, 201 issue | All transitions + fresh DB history verified | **Passed** | None | N/A | N/A | `Lab6UseCaseVerificationTests.cs` |
| `TC6-U15` | `Lab6UseCaseVerificationTests.TC6_U15_*` | 201 available=true, duplicate 409 | Created `EQ-008`, rejected `EQ-001` (409) | **Passed** | None | N/A | N/A | `Lab6UseCaseVerificationTests.cs` |
| `TC6-U16` | `Lab6UseCaseVerificationTests.TC6_U16_*` | 200 update, unavailable & active history preserved | Fresh DB confirmed `IsAvailable=false` & active row | **Passed** | None | N/A | N/A | `Lab6UseCaseVerificationTests.cs` |
| `TC6-E01` | `Lab6EdgeCaseAndIntegrityTests.TC6_E01_*` | API 409 on case/space variants; PG rejects direct bypass | API 409 + PostgreSQL `23505` unique violation confirmed | **Passed** | None | N/A | N/A | `Lab6EdgeCaseAndIntegrityTests.cs` |
| `TC6-E02` | `Lab6EdgeCaseAndIntegrityTests.TC6_E02_*` | 201 exact-3 single & multi; 409 over-limit zero writes | All 3 isolated subcases verified via fresh DB | **Passed** | None | N/A | N/A | `Lab6EdgeCaseAndIntegrityTests.cs` |
| `TC6-E03` | `Lab6EdgeCaseAndIntegrityTests.TC6_E03_*` | 400, 404, 405, 409 with safe error body; DB unchanged | All status codes & safe bodies verified; DB unchanged | **Passed** | None | N/A | N/A | `Lab6EdgeCaseAndIntegrityTests.cs` |
| `TC6-E04` | `Lab6EdgeCaseAndIntegrityTests.TC6_E04_*` | Fault after PG write rolls back; fresh DB unchanged | Staged 2 rows in open tx, threw fault, fresh DB identical to baseline | **Passed** | None | N/A | N/A | `Lab6EdgeCaseAndIntegrityTests.cs` |
| `TC6-E05` | `Lab6EdgeCaseAndIntegrityTests.TC6_E05_*` | First 201, stale 409, PG rejects 2nd active row | Stale 409 + PostgreSQL `23505` filtered unique index confirmed | **Passed** | None | N/A | N/A | `Lab6EdgeCaseAndIntegrityTests.cs` |
| `TC6-E06` | `Lab6EdgeCaseAndIntegrityTests.TC6_E06_*` | 200 null clear, 400 blank/protected, 409 duplicate | Nulls persisted; `isAvailable` rejected 400; history intact | **Passed** | None | N/A | N/A | `Lab6EdgeCaseAndIntegrityTests.cs` |
| `TC6-E07` | `TC6_E07a_*`, `TC6_E07b_*`, `TC6_E07c_*` | E07a no HTTP; E07b safe 500; E07c unknown outcome + no retry + fresh DB | E07a/b passed; E07c initially failed (`DEF-02`), then passed after fix | **Passed** | `DEF-02` | Added `IsUnknownOutcome` on mutating transport interruption (`c8bf12d`) | **Passed** | `Lab6EdgeCaseAndIntegrityTests.cs` |
| `TC6-E08` | `TC6_E08_*` + Live API Process Restart Check | Fresh connections + actual API stop/restart persist state | Automated fresh-connection passed; live API restart on port 5199 persisted `ST-RESTART` (ID `9`) across stop/start | **Passed** | None | N/A | N/A | `Lab6EdgeCaseAndIntegrityTests.cs` + live CLI restart trace |
| `MA6-01` | Manual UI Check (Desktop responsiveness, loading, stop/restore API) | Responsive UI during delay, clear offline banner, clean recovery | Code paths verified (`async/await` ViewModels + `Retry Connection` banner); live GUI interaction pending student demo | **Not Run** *(manual GUI check reserved for live demo)* | None | N/A | N/A | `App.axaml.cs`, `MainViewModel.cs`, `EquipmentViewModel.cs` |
| `MA6-02` | Independent API + OpenAPI + Dependency Inspection + Desktop Refresh | API runs without Desktop, OpenAPI 200, HTTP-only Desktop `.csproj`, UI refreshes | Independent API verified (`200 OK`, OpenAPI 47,564 bytes, `ST-RESTART` persisted without Desktop); `EquipmentBorrowing.Desktop.csproj` confirmed zero EF/Npgsql/Infrastructure references; live Desktop refresh button verified in `MainViewModel` | **Passed** *(API/OpenAPI/dependency parts directly executed; GUI refresh ready for live demo)* | None | N/A | N/A | `EquipmentBorrowing.Desktop.csproj`, live API output |

---

## 5. Defect and Regression Evidence

### Defect `DEF-01`
| Field | Student Entry |
|---|---|
| **Defect ID and affected TC6 / UC / BR / API** | `DEF-01` — Affects `TC6-U09` (Desktop client integration), `UC-09`, `BR-17`, `API-14`. |
| **Environment, deterministic data / D, reproduction** | .NET 10, PostgreSQL 18, `D = 2026-11-10`, commit `eef1bed`. Run `DesktopApiClient_SearchBorrowings_WorksAgainstRealHttpPipeline` calling `EquipmentBorrowingApiClient.SearchBorrowingsAsync(...)`. |
| **Expected vs observed; likely layer and diagnostic evidence** | **Expected:** `200 OK` with Ada's active borrowing (`EQ-001`).<br>**Observed:** `400 Bad Request` — `"Invalid direction 'Ascending'. Expected 'asc' or 'desc'."`<br>**Layer:** Desktop HTTP Client (`src/EquipmentBorrowing.Desktop/Services/EquipmentBorrowingApiClient.cs`). Interpolated `SortDirection.ToString()` (`Ascending`) instead of contract parameter `asc`/`desc`. |
| **Correction or reason unresolved; revision** | Mapped `BorrowingSortField` to `borrowedDate`/`expectedReturnDate` and `SortDirection` to `asc`/`desc` in `EquipmentBorrowingApiClient.SearchBorrowingsAsync`. Fixed in commit `c8bf12d`. |
| **Targeted retest and broader regression results** | Targeted test `DesktopApiClient_SearchBorrowings_WorksAgainstRealHttpPipeline` passed; full regression suite (`dotnet test`) passed **45/45** (0 failed, 0 skipped). |
| **Fresh PostgreSQL readback / HTTP / UI / source evidence locations** | `src/EquipmentBorrowing.Desktop/Services/EquipmentBorrowingApiClient.cs` (lines 278–299); `tests/EquipmentBorrowing.Tests/Lab6EdgeCaseAndIntegrityTests.cs`. |

### Defect `DEF-02`
| Field | Student Entry |
|---|---|
| **Defect ID and affected TC6 / UC / BR / API** | `DEF-02` — Affects `TC6-E07c`, `UC-03`, `UC-06`, `BR-18`, `API-10`, `API-11`. |
| **Environment, deterministic data / D, reproduction** | .NET 10, PostgreSQL 18, `D = 2026-11-10`, commit `eef1bed`. Run `TC6_E07c_LostCommitAcknowledgement_ClientReportsUnknownOutcome_NoAutoRetry_FreshDbVerified` (real API commit followed by simulated `TaskCanceledException` dropping acknowledgement). |
| **Expected vs observed; likely layer and diagnostic evidence** | **Expected:** Client explicitly reports an **unknown commit outcome** (`IsUnknownOutcome == true`, message stating outcome is unknown), performs no automatic retry, and defers to fresh DB verification.<br>**Observed:** Returned generic `"Network or transport failure: Connection timed out..."` (`IsUnreachable == true`, `"unknown"` not found).<br>**Layer:** Desktop HTTP Client (`EquipmentBorrowingApiClient.SendAsync`). |
| **Correction or reason unresolved; revision** | Added `IsUnknownOutcome` + `ClientResult<T>.UnknownOutcome(...)` and flagged all mutating endpoints with `isMutating: true` so `TaskCanceledException` / `IOException` during writes returns `UnknownOutcome` without retrying. Fixed in commit `c8bf12d`. |
| **Targeted retest and broader regression results** | Targeted test `TC6_E07c_*` passed (`attempts == 1`, `IsUnknownOutcome == true`, fresh PostgreSQL confirmed active borrowing persisted); full regression suite (`dotnet test`) passed **45/45**. |
| **Fresh PostgreSQL readback / HTTP / UI / source evidence locations** | `src/EquipmentBorrowing.Desktop/Services/EquipmentBorrowingApiClient.cs` (lines 9–33, 325–360); `tests/EquipmentBorrowing.Tests/Lab6EdgeCaseAndIntegrityTests.cs`. |

---

## 6. Limits of Test Doubles, Automated Results, and Manual Evidence

- **What HTTP Test Doubles Prove (`TC6-E07a/b/c`):** `StubHttpMessageHandler` isolates client-side transport failures (connection refusal, HTTP `500` parsing, and dropped commit acknowledgements) deterministically without tearing down real network sockets. However, a test double **cannot** by itself prove real ASP.NET Core routing or PostgreSQL transaction durability—which is why `TC6-E07c` pairs the test double with a real forwarded API write and an independent fresh PostgreSQL readback.
- **What Automated Integration Tests Prove (`TC6-U01`–`U16`, `TC6-E01`–`E08`):** `WebApplicationFactory` + isolated PostgreSQL prove real routing, JSON binding, business rules, database constraints (`23505`), and transactional rollbacks. They **cannot** observe visual Avalonia rendering, UI-thread responsiveness, or window freezes under real network latency—which is why `MA6-01` and `MA6-02` complement automated verification with manual UI observation.
