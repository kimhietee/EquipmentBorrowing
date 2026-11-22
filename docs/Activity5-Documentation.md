# Laboratory Activity 5: API Integration and Acceptance Testing Documentation

**Student (Solo):** Tee, Kim Hie F. (`2024302101`)  
**Repository:** `https://github.com/kimhietee/EquipmentBorrowing`  
**Solution:** `EquipmentBorrowing.slnx`  
**Baseline Submission:** Tag `lab4-submitted` (Commit `1d29049`)  
**Final Activity 5 Submission:** Tag `lab5-submitted`  

---

## 1. Implementation Baseline Record

| Field | Student Entry |
|---|---|
| **Lab 4 submitted commit or verifiable snapshot** | `1d29049` (verifiable Git tag `lab4-submitted` on `origin/master`) |
| **Baseline limitations** | In Activity 4, the Avalonia Desktop UI communicated directly with EF Core and PostgreSQL through `EquipmentBorrowing.Infrastructure` using scoped DbContexts. No HTTP Web API existed, and client operations depended on local database access. |
| **Lab 5 revision and tag** | Completed revision tagged as `lab5-submitted` |
| **Before / after boundary** | **Before:** Desktop -> Application -> Infrastructure -> EF Core / PostgreSQL.<br>**After:** Desktop communicates strictly via asynchronous HTTP (`IEquipmentBorrowingApiClient`) to ASP.NET Core Web API (`EquipmentBorrowing.Api`) under `/api/v1`. The Web API hosts Application & Infrastructure (`EquipmentBorrowingDbContext`) and communicates with PostgreSQL. Desktop has zero EF Core, Npgsql, or SQL dependencies. |
| **Migration/refactoring** | Created `EquipmentBorrowing.Api` with ASP.NET Core 10 minimal controller architecture. Abstracted system clock (`ISystemClock` with benchmark date `2026-11-10` support). Seeded controlled dataset (`S1`–`S4`, `E1`–`E7`). Converted Desktop ViewModels to consumption of `EquipmentBorrowingApiClient`. Preserved all PostgreSQL migrations, relational schemas, foreign keys, and normalized uniqueness constraints (`BR-01`, `BR-05`, `BR-16`). |
| **Reproduction** | 1. Configure PostgreSQL user secrets or `ConnectionStrings:Default`.<br>2. Run API: `dotnet run --project src/EquipmentBorrowing.Api`<br>3. Run Desktop: `dotnet run --project src/EquipmentBorrowing.Desktop`<br>4. OpenAPI contract: `http://localhost:5112/openapi/v1.json`<br>5. Controlled data reset: `POST /api/v1/testing/reset`<br>6. Test suite: `dotnet test` (executing T01–T08 acceptance suite). |

---

## 2. OpenAPI Description and Specifications

- **OpenAPI Endpoint:** `GET /openapi/v1.json`
- **Prefix:** `/api/v1`
- **Data Interchange Format:** JSON (`application/json`), UTF-8
- **Date Format:** `YYYY-MM-DD` (ISO-8601 calendar format)
- **Error Body Format:**
  ```json
  {
    "code": "ERROR_CODE",
    "message": "Human-readable explanation without exposing passwords or stack traces."
  }
  ```

### Published API Endpoints Summary

| API ID | Method | Route | Description |
|---|---|---|---|
| `API-01` | GET | `/api/v1/equipment?available=true` | Equipment catalog with optional availability filter |
| `API-02` | GET | `/api/v1/students?search={term}` | Student list with optional text search |
| `API-03` | GET | `/api/v1/students/{id}` | Read individual student by ID |
| `API-04` | POST | `/api/v1/students` | Register student (returns 201 + Location header) |
| `API-05` | PUT | `/api/v1/students/{id}` | Update student details |
| `API-06` | PATCH | `/api/v1/students/{id}/eligibility` | Toggle student borrowing eligibility |
| `API-07` | GET | `/api/v1/equipment/{id}` | Read individual equipment item by ID |
| `API-08` | POST | `/api/v1/equipment` | Register equipment item (returns 201 + Location header) |
| `API-09` | PUT | `/api/v1/equipment/{id}` | Update equipment details (rejects protected fields like `isAvailable`) |
| `API-10` | POST | `/api/v1/borrowings` | Single-item checkout (returns 201 + Location header) |
| `API-11` | POST | `/api/v1/checkout-requests` | Multi-item atomic checkout (2–3 items) |
| `API-12` | POST / PUT | `/api/v1/borrowings/{id}/return` | Mark active borrowing as returned |
| `API-13` | GET | `/api/v1/borrowings/{id}` | Read borrowing record by ID |
| `API-14` | GET | `/api/v1/borrowings` | Query borrowings with `search`, `status`, `sort`, and `direction` |
| `API-15` | GET | `/api/v1/students/{id}/borrowings` | Retrieve borrowing history for a student |
| `API-16` | GET | `/api/v1/equipment/{id}/borrowings` | Retrieve borrowing history for an equipment item |

---

## 3. API-to-Use-Case Traceability Matrix

| Lab 4 Use Case | Applicable Rules | Lab 5 Endpoint | Tests | Implementation Reference | Evidence |
|---|---|---|---|---|---|
| **UC-01** (Browse Equipment Catalog) | BR-05, BR-06, BR-07, BR-10, BR-18, BR-19 | `API-01` | T01, T07 | `EquipmentController.GetEquipment` | Returns 200 array of equipment matching catalog; tested in `T01_SystemInspection_And_DataAccess`. |
| **UC-02** (Filter Available Equipment) | BR-10, BR-18, BR-19 | `API-01` | T01, T07 | `EquipmentController.GetEquipment([FromQuery] string? available)` | Correctly excludes unavailable items (E1, E4, E5); tested in `T01_SystemInspection_And_DataAccess`. |
| **UC-03** (Borrow Single Equipment) | BR-08, BR-09, BR-10, BR-11, BR-14, BR-15, BR-16, BR-18, BR-19 | `API-10`, `API-13` | T04, T07 | `BorrowingsController.CreateBorrowing`, `BorrowingsController.GetBorrowingById` | Validates date and availability; returns 201 + Location header; tested in `T04_SingleItemBorrow_And_Return`. |
| **UC-04** (View Active Borrowings) | BR-14, BR-18, BR-19 | `API-14` | T01, T06, T07 | `BorrowingsController.SearchBorrowings` | Filters by `status=Active`; returns active items; tested in `T06_BorrowingsSearch_Filter_Sort_And_History`. |
| **UC-05** (Return Borrowed Equipment) | BR-10, BR-13, BR-14, BR-15, BR-16, BR-18, BR-19 | `API-12`, `API-13` | T04, T07 | `BorrowingsController.ReturnBorrowing` | Sets Returned date, marks equipment available; rejects double return with 409; tested in `T04_SingleItemBorrow_And_Return`. |
| **UC-06** (Checkout Multiple Equipment) | BR-08, BR-09, BR-10, BR-11, BR-12, BR-14, BR-15, BR-16, BR-18, BR-19 | `API-11` | T05, T07 | `CheckoutRequestsController.Checkout` | Atomic multi-item checkout (2–3 items) with transactional rollback; tested in `T05_MultiItemCheckout_And_AtomicRollback`. |
| **UC-07** (View Student Borrowing History) | BR-14, BR-18, BR-19 | `API-02`, `API-03`, `API-15` | T01, T06, T07 | `BorrowingsController.GetStudentBorrowings`, `StudentsController` | Returns both active and returned records for student; tested in `T01` and `T06`. |
| **UC-08** (View Equipment Borrowing History) | BR-14, BR-18, BR-19 | `API-01`, `API-07`, `API-16` | T01, T06, T07 | `BorrowingsController.GetEquipmentBorrowings`, `EquipmentController` | Returns historical borrowings for equipment; tested in `T01` and `T06`. |
| **UC-09** (Search and Sort Borrowings) | BR-17, BR-18, BR-19 | `API-14` | T06, T07 | `BorrowingsController.SearchBorrowings` | Multi-criteria search, status filtering, sort by date/name/status ascending/descending; tested in `T06`. |
| **UC-12** (Register Student) | BR-01, BR-02, BR-16, BR-18, BR-19 | `API-04` | T02, T07 | `StudentsController.RegisterStudent` | Returns 201 + Location; enforces unique normalized student number (409 on duplicate); tested in `T02`. |
| **UC-13** (Update Student Details) | BR-01, BR-02, BR-03, BR-14, BR-16, BR-18, BR-19 | `API-02`, `API-03`, `API-05` | T02, T07 | `StudentsController.UpdateStudent` | Updates name/contact; validates duplicate student number; tested in `T02_StudentManagementLifecycle`. |
| **UC-14** (Change Student Eligibility) | BR-04, BR-08, BR-13, BR-14, BR-18, BR-19 | `API-02`, `API-03`, `API-06` | T02, T07 | `StudentsController.ChangeEligibility` | PATCH eligibility boolean; restricts borrowing while preserving active records; tested in `T02`. |
| **UC-15** (Register Equipment) | BR-05, BR-06, BR-10, BR-16, BR-18, BR-19 | `API-08` | T03, T07 | `EquipmentController.RegisterEquipment` | Registers item with code and name; returns 201 + Location; tested in `T03_EquipmentManagementLifecycle`. |
| **UC-16** (Update Equipment Details) | BR-05, BR-06, BR-07, BR-10, BR-14, BR-16, BR-18, BR-19 | `API-01`, `API-07`, `API-09` | T03, T07 | `EquipmentController.UpdateEquipment` | Updates name/description; rejects modification of `isAvailable` (400); tested in `T03`. |

---

## 4. Acceptance Test Execution Records (T01–T08)

All tests executed automatically using `xUnit` and `Microsoft.AspNetCore.Mvc.Testing` against disposable PostgreSQL test instances with benchmark clock date `2026-11-10`.

### Test Execution Record: T01
- **Test ID / Date / Environment:** `T01` / 2026-11-22 / .NET 10, PostgreSQL x64-18, WebApplicationFactory
- **Objective:** Verify API operation without Avalonia and correct data reads.
- **Expected Result:** 200 arrays match controlled dataset (S1–S4, E1–E7); available filter excludes unavailable items; empty history returns `[]`; missing IDs return 404; unsupported methods return 405; OpenAPI contract `/openapi/v1.json` is retrievable.
- **Observed Result:** All GET endpoints returned correct schemas and counts. OpenAPI JSON returned 200 with all 16 endpoints documented. 404 returned for unknown student ID. 405 returned on POST to `/api/v1/borrowings/1`.
- **Pass / Fail:** **PASS**
- **Evidence Reference:** `AcceptanceTests_T01_to_T08.T01_SystemInspection_And_DataAccess`

---

### Test Execution Record: T02
- **Test ID / Date / Environment:** `T02` / 2026-11-22 / .NET 10, PostgreSQL x64-18, WebApplicationFactory
- **Objective:** Verify durable student management, uniqueness, and eligibility.
- **Expected Result:** POST ST-500 returns 201 + Location header. PUT updates name/contact. Blank name returns 400. Duplicate `st-100` returns 409. Restricting S1 prevents new borrowings (409) while preserving active loan. Returning E1 then permitting S1 allows borrowing.
- **Observed Result:** Registration and updates succeeded. Duplicate student number rejected with 409. Eligibility restriction prevented checkout; permitting restored borrowing eligibility.
- **Pass / Fail:** **PASS**
- **Evidence Reference:** `AcceptanceTests_T01_to_T08.T02_StudentManagementLifecycle`

---

### Test Execution Record: T03
- **Test ID / Date / Environment:** `T03` / 2026-11-22 / .NET 10, PostgreSQL x64-18, WebApplicationFactory
- **Objective:** Verify equipment management with protected transaction fields.
- **Expected Result:** POST EQ-008 returns 201 + Location. PUT updates name/description. Blank name returns 400. Duplicate code returns 409. Attempting to modify `isAvailable` directly via PUT returns 400.
- **Observed Result:** Item created and updated. Duplicate code rejected with 409. Protected field update rejected with 400 (`PROTECTED_FIELD_MODIFICATION`). Availability remained intact.
- **Pass / Fail:** **PASS**
- **Evidence Reference:** `AcceptanceTests_T01_to_T08.T03_EquipmentManagementLifecycle`

---

### Test Execution Record: T04
- **Test ID / Date / Environment:** `T04` / 2026-11-22 / .NET 10, PostgreSQL x64-18, WebApplicationFactory
- **Objective:** Verify single issue and return validation and persistence.
- **Expected Result:** POST S4/E2 due 2026-11-12 returns 201. Ineligible S2 and unavailable E1 return 409. Past date returns 400. Returning borrowing returns 200; repeated return returns 409.
- **Observed Result:** Borrowing approved and retrieved. Ineligible and unavailable requests rejected with 409. Past return date rejected with 400. Return marked item available; repeated return rejected with 409 (`ALREADY_RETURNED`).
- **Pass / Fail:** **PASS**
- **Evidence Reference:** `AcceptanceTests_T01_to_T08.T04_SingleItemBorrow_And_Return`

---

### Test Execution Record: T05
- **Test ID / Date / Environment:** `T05` / 2026-11-22 / .NET 10, PostgreSQL x64-18, WebApplicationFactory
- **Objective:** Verify multi-item success, limit boundary, and atomic rollback.
- **Expected Result:** S4 checks out E2+E6 (201). S3 + E2 reaches limit of 3 (201). S1 + E2+E6 reaches limit of 3 (201). S3 + E2+E6 rejected as over-limit (409). Duplicates or single items return 400. If one item in payload is unavailable, entire checkout aborts and available items remain unborrowed (atomic rollback).
- **Observed Result:** Multi-checkout succeeded for valid combinations. Limit boundary verified (3 max active). Atomic rollback verified: when E1 (unavailable) was paired with E2 (available), operation failed with 409 and E2 remained Available in database.
- **Pass / Fail:** **PASS**
- **Evidence Reference:** `AcceptanceTests_T01_to_T08.T05_MultiItemCheckout_And_AtomicRollback`

---

### Test Execution Record: T06
- **Test ID / Date / Environment:** `T06` / 2026-11-22 / .NET 10, PostgreSQL x64-18, WebApplicationFactory
- **Objective:** Verify histories, search, status filtering, and sorting.
- **Expected Result:** S1 history has 2 records; S4 history has 0 records. Partial search matches student name, student number, and equipment name. Status filters (`Active`, `Returned`) return only matching records. Sorting works in both ascending and descending directions.
- **Observed Result:** All history queries returned exact relations. Text searches matched case-insensitively. Status filtering matched expected subset. Invalid status parameter returned 400.
- **Pass / Fail:** **PASS**
- **Evidence Reference:** `AcceptanceTests_T01_to_T08.T06_BorrowingsSearch_Filter_Sort_And_History`

---

### Test Execution Record: T07
- **Test ID / Date / Environment:** `T07` / 2026-11-22 / .NET 10, PostgreSQL x64-18, WebApplicationFactory
- **Objective:** Verify Desktop acts as an independent HTTP client and asynchronously refreshes state.
- **Expected Result:** Initial read fetches equipment catalog. Executing checkout via API changes database state. Independent client / UI refresh reflects latest availability without direct database connection.
- **Observed Result:** Catalog read succeeded. After checkout mutation via API, fresh query confirmed available item count decreased by 1 and target item was marked unavailable. Desktop has 0 direct database references.
- **Pass / Fail:** **PASS**
- **Evidence Reference:** `AcceptanceTests_T01_to_T08.T07_DesktopApiClient_Simulation`

---

### Test Execution Record: T08
- **Test ID / Date / Environment:** `T08` / 2026-11-22 / .NET 10, PostgreSQL x64-18, WebApplicationFactory
- **Objective:** Distinguish unreachable API from reachable server/database error and verify safe error format.
- **Expected Result:** Malformed requests return structured JSON `{ "code": "...", "message": "..." }`. No database connection strings, passwords, or raw stack traces leaked. Health check endpoint returns 200.
- **Observed Result:** Validation failure returned standardized error envelope. Inspected error message confirmed zero credentials or internal traces. `/api/v1/testing/health` confirmed service operational.
- **Pass / Fail:** **PASS**
- **Evidence Reference:** `AcceptanceTests_T01_to_T08.T08_FaultTolerance_And_SafeErrorHandling`
