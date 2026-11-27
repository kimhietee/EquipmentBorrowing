# Equipment Borrowing System - Laboratory Activity 1

## 1. Solution Structure

- **Domain** - the core concepts of the problem (`Student`, `Equipment`,
  `Borrowing`, `BorrowingStatus`). No dependencies on any other project.
- **Application** - the use case (`BorrowEquipmentService`) and the
  repository interfaces it depends on (`IStudentRepository`,
  `IEquipmentRepository`, `IBorrowingRepository`). Depends only on Domain.
- **Infrastructure** - in-memory `List<T>` based implementations of those
  interfaces. Depends on both Domain and Application.
- **Tests** - automated tests exercising `BorrowEquipmentService` through
  the in-memory repositories, proving one success case and three failure
  cases.

## 2. Dependency Direction

```text
Tests -> Infrastructure -> Application -> Domain
                 \_______________________/
```

Infrastructure depends on Application (to implement its interfaces) and on
Domain. Application depends only on Domain. Domain depends on nothing.
Dependencies always point inward, toward Domain.

## 3. Use Case Mapping

```text
Actor: Student
Use Case: Borrow Equipment
Application Service: BorrowEquipmentService
Domain Objects Used: Student, Equipment, Borrowing, BorrowingStatus
Repository Interfaces Used: IStudentRepository, IEquipmentRepository, IBorrowingRepository
Infrastructure Implementations Used: InMemoryStudentRepository, InMemoryEquipmentRepository, InMemoryBorrowingRepository
```

## 4. Reflection

**1. Why should the application service depend on a repository interface
instead of directly depending on a database implementation?**
So the business logic only cares about *what* it needs (find a student,
save a borrowing), not *how* that happens. The storage technology can
change - or be replaced with an in-memory fake for testing, as this
activity does - without changing any business logic.

**2. Which parts of your current solution could remain unchanged if SQLite
were added later?**
All of Domain and Application. Only Infrastructure would change: a new
`SqliteEquipmentRepository` etc. would be added, implementing the same
interfaces the in-memory versions implement today.

**3. Which project would eventually contain Avalonia Views?**
A new project (e.g. `EquipmentBorrowing.Presentation`) that references
Application, since the UI's job is to call application services and
display their results.

**4. Should an Avalonia button directly execute database queries? Why or
why not?**
No. That would collapse the layering built here - the UI would become
tightly coupled to one database technology, business rules would end up
scattered inside click handlers, and nothing could be unit tested without a
real database running.

**5. What part of your implementation represents the actual business
operation requested by the actor?**
`BorrowEquipmentService.BorrowAsync()` - the only place where the "can this
borrow happen?" decision is made.

---

# Laboratory Activity 3 - From In-Memory Data to Persistent Storage

## 1. Relational Database Design

![Database diagram](src/docs/database-diagram.png)

| Table | Key columns | Constraints |
|---|---|---|
| **Students** | `Id` (PK) | `StudentNumber` unique, max 20; `Name` required, max 100; `IsAllowedToBorrow` required |
| **Equipment** | `Id` (PK) | `Name` unique, max 100; `Type` required, max 50, indexed; `IsAvailable` required |
| **Borrowings** | `Id` (PK), `StudentId` (FK), `EquipmentId` (FK) | `DateBorrowed`, `ExpectedReturnDate` required; `ReturnedAt` optional (NULL until returned); `Status` stored as text (`Active`/`Returned`) |

**Relationships:** one Student has many Borrowings; one Equipment item appears in many Borrowings over time; each Borrowing belongs to exactly one Student and one Equipment item. Foreign keys use `ON DELETE RESTRICT`, so a student or item with history cannot be deleted.

**Indexes:** unique `Students.StudentNumber`; unique `Equipment.Name`; `Equipment.Type`; composite `Borrowings(StudentId, Status)` for the "active borrowings per student" rule; and a filtered unique index on `Borrowings.EquipmentId WHERE Status = 'Active'`, so an item can never have two active loans at once. Borrowings store only IDs, never copies of student or equipment data.

## 2. SQLite and EF Core

Added to `EquipmentBorrowing.Infrastructure`: `Microsoft.EntityFrameworkCore.Sqlite` and `Microsoft.EntityFrameworkCore.Design`. The Desktop project references `Microsoft.Extensions.DependencyInjection`. `dotnet-ef` was installed as a global tool. All EF Core code stays in Infrastructure; Domain and Application have no EF references. The database file is `%LOCALAPPDATA%\EquipmentBorrowing\equipmentborrowing.db`, so it does not depend on the working directory.

## 3. DbContext

`EquipmentBorrowingDbContext` represents one session with the database. It exposes `Students`, `Equipment`, and `Borrowings`, loads the entity mappings from the `IEntityTypeConfiguration<T>` classes in `Persistence/Configurations`, tracks changes to loaded entities, and translates `SaveChangesAsync` into SQL inside a transaction. Only Infrastructure classes use it; Views and ViewModels never see it.

## 4. Repository Transition

```text
Lab 2:  IEquipmentRepository -> InMemoryEquipmentRepository (List<T>)
Lab 3:  IEquipmentRepository -> EfEquipmentRepository -> EquipmentBorrowingDbContext -> SQLite
```

Interfaces gained only what Lab 3 needed (`GetAvailableAsync`, `GetActiveBorrowingDetailsAsync`) plus `IUnitOfWork`. `IUnitOfWork.SaveChangesAsync` lets the services save the equipment change and the new borrowing together in one transaction. The services still depend only on interfaces.

## 5. Migration Process

```powershell
dotnet tool update --global dotnet-ef
dotnet ef migrations add InitialCreate --project src/EquipmentBorrowing.Infrastructure --output-dir Migrations
dotnet ef database update --project src/EquipmentBorrowing.Infrastructure
```

The app also calls `Database.MigrateAsync()` at startup, which applies only pending migrations and never drops or recreates the database. Seed data (3 students, 6 equipment items, 1 active borrowing) is inserted only when the Students table is empty.

## 6. Generated SQL

> PASTE YOUR REAL OUTPUT HERE (see instructions in the hand-off notes). Keep the LINQ blocks; replace the SQL with what EF Core actually logged.

**Query A - Active borrowings with student and equipment (`EfBorrowingRepository.GetActiveBorrowingDetailsAsync`)**

```csharp
from b in _db.Borrowings.AsNoTracking()
join s in _db.Students on b.StudentId equals s.Id
join e in _db.Equipment on b.EquipmentId equals e.Id
where b.Status == BorrowingStatus.Active
orderby b.ExpectedReturnDate
select new ActiveBorrowingDetails(b.Id, s.StudentNumber, s.Name, e.Name, b.DateBorrowed, b.ExpectedReturnDate);
```
```sql
-- paste logged SQL here (expected: SELECT ... FROM "Borrowings" AS "b"
--   INNER JOIN "Students" AS "s" ... INNER JOIN "Equipment" AS "e" ...
--   WHERE "b"."Status" = 'Active' ORDER BY "b"."ExpectedReturnDate")
```
*Explanation:* EF Core turns the two LINQ joins into SQL INNER JOINs on the foreign keys, filters on the text-converted enum, and returns only the columns the screen needs, so no full entities are loaded.

**Query B - Available equipment (`EfEquipmentRepository.GetAvailableAsync`)**

```csharp
_db.Equipment.AsNoTracking().Where(e => e.IsAvailable).OrderBy(e => e.Name).ToListAsync();
```
```sql
-- paste logged SQL here (expected: SELECT ... FROM "Equipment" AS "e"
--   WHERE "e"."IsAvailable" ORDER BY "e"."Name")
```
*Explanation:* the C# predicate becomes a SQL WHERE clause evaluated by SQLite, so only matching rows leave the database.

**Query C - Active borrowings for a student (`CountActiveBorrowingsByStudentAsync`)** is an `COUNT(*)` query filtered by `StudentId` and `Status`, served by the composite index.

## 7. Tracking and No-Tracking

| Operation | Behavior | Why |
|---|---|---|
| Equipment list, student list, available equipment, active-borrowing details | `AsNoTracking()` | Display only. No change tracking is needed, so EF skips the snapshot overhead. |
| `GetByIdAsync` for Equipment, Student, Borrowing | Tracked | Borrow and Return change `IsAvailable`, `Status`, and `ReturnedAt`. EF detects the changes and writes them on `SaveChangesAsync`. |

## 8. Persistence Demonstration

1. Started the app; Equipment list loaded from SQLite. 2. Borrowed an item and saw it in Active Borrowings. 3. Closed the app completely and restarted: the borrowing was still listed and the item still unavailable. 4. Returned it, closed and restarted: the borrowing was gone from Active Borrowings and the item was available again. (Screenshots in `docs/`.)

## 9. Architectural Reflection

1. **Why no rewrite?** The Views, ViewModels, and services depend on repository interfaces. Only the implementations behind them changed, plus the registrations in the composition root.
2. **Why shouldn't the ViewModel use DbContext?** It would tie presentation code to EF Core and SQLite, mix persistence into UI logic, and make the business rules and ViewModels untestable without a database.
3. **What does the repository implementation do now?** It translates application requests ("get available equipment", "add a borrowing") into EF Core queries and commands against the DbContext.
4. **Purpose of a migration?** It is a versioned, repeatable description of schema changes, so the database can be built from the repository history instead of being created by hand.
5. **Why foreign keys?** They guarantee every borrowing points to a real student and a real equipment item, and they prevent deleting records that still have borrowing history.
6. **Why AsNoTracking for read-only queries?** EF does not need to track entities it will never save, which saves memory and time and avoids stale tracked copies.
7. **If SQLite were replaced?** Only Infrastructure changes: the provider package, the connection string, and possibly a regenerated migration. Domain, Application, ViewModels, and Views stay the same.

---

# Laboratory Activity 4 - Advanced Data-Driven Workflows and PostgreSQL Integration

**Student (Solo):** Tee, Kim Hie F. (`2024302101`)

## 1. Prerequisites and Installation

- **.NET 10 SDK** (`net10.0`)
- **PostgreSQL** (local instance listening on `localhost:5432`)
- **Visual Studio** (set `EquipmentBorrowing.Desktop` as Startup Project) or **.NET CLI** (`dotnet-ef` `10.0.12` if running EF commands from CLI)

## 2. Secret-Free Configuration

No database password is stored in `appsettings.json` or committed to Git. `src/EquipmentBorrowing.Desktop/appsettings.json` contains only a placeholder (`Password=SET_IN_USER_SECRETS`).

Configure your local PostgreSQL connection string using **.NET User Secrets** (or an environment variable):

```powershell
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5432;Database=equipment_borrowing;Username=postgres;Password=YOUR_LOCAL_PASSWORD" --project src/EquipmentBorrowing.Desktop
```

Or via environment variable for the current terminal session:

```powershell
$env:ConnectionStrings__Default = "Host=localhost;Port=5432;Database=equipment_borrowing;Username=postgres;Password=YOUR_LOCAL_PASSWORD"
```

Configuration precedence in `App.axaml.cs` (and `DesignTimeDbContextFactory.cs`):
1. `appsettings.json` (placeholder)
2. User Secrets (`UserSecretsId: 79c0898e-6498-434e-b445-f26d621c2941`)
3. Environment variable `ConnectionStrings__Default`

## 3. Migrations and Initial Data

Apply migrations to a clean PostgreSQL database either from CLI or Visual Studio Package Manager Console (with `EquipmentBorrowing.Desktop` as Startup Project and `EquipmentBorrowing.Infrastructure` as Default Project):

```powershell
dotnet ef database update --project src/EquipmentBorrowing.Infrastructure --startup-project src/EquipmentBorrowing.Desktop
```

At application startup (`App.axaml.cs` -> `InfrastructureSetup.InitializeDatabaseAsync` -> `DatabaseInitializer.InitializeAsync`):
- `db.Database.MigrateAsync()` applies any pending migrations without dropping or recreating existing data.
- Seed data (3 students, 6 equipment items, 1 active borrowing, 1 returned borrowing) is inserted **only** when the `Students` table is empty.
- If PostgreSQL is unavailable at startup, the window still opens with a recoverable warning banner and a **Retry Connection** action instead of crashing.

## 4. Running and Testing

- **Visual Studio:** Set `EquipmentBorrowing.Desktop` as Startup Project and press `F5`.
- **CLI:**
  ```powershell
  dotnet run --project src/EquipmentBorrowing.Desktop
  ```
- **Automated Unit + Disposable PostgreSQL Integration Tests:**
  ```powershell
  dotnet test
  ```
  > `PostgresIntegrationTests` creates and drops a separate disposable database (`equipment_borrowing_test`) using your configured local PostgreSQL credentials, leaving your main `equipment_borrowing` database untouched.

## 5. Key Architecture, Context Lifetime, and Transaction Decisions

- **Layering:** Strictly preserved:
  `Avalonia View` -> `ViewModel` -> `Application Service` -> `Repository Abstraction` -> `EF Core Infrastructure` -> `PostgreSQL`.
  Views and ViewModels have no `DbContext`, SQL, connection string, or migration references.
- **Per-Operation `DbContext` Lifetime (`IOperationScopeRunner` / `ServiceScopeRunner`):**
  `EquipmentBorrowingDbContext`, EF repositories, `EfUnitOfWork`, and all Application Services are registered as `Scoped`. Long-lived ViewModels execute every async query and command inside an isolated `IServiceScope` (`CreateAsyncScope()`). This prevents concurrent `DbContext` collisions during async UI loading, prevents stale `ChangeTracker` caches across retries, and ensures fresh PostgreSQL reads after failures (`BR-15`, `BR-18`, `BR-19`).
- **Atomic Transactions & Revalidation (`BR-15`, `BR-18`):**
  Write operations (`BorrowAsync`, `CheckoutMultipleAsync`, `ReturnAsync`, student/equipment registration and updates) execute inside explicit PostgreSQL transactions via `IUnitOfWork` and `TransactionExecutor`:
  - Eligibility, references, active borrowing count (max 3), item availability, and local calendar return dates (`expectedReturnDate.Date > checkoutDate.Date`) are revalidated inside the transaction boundary.
  - Known pre-commit errors and in-transaction failures roll back cleanly with zero partial changes and sanitized error messages (never exposing credentials).
  - Connection loss during `CommitTransactionAsync` is detected via `IPersistenceExceptionClassifier` (`NpgsqlPersistenceExceptionClassifier`) and reported as `OperationStatus.UnknownOutcome` without automatic retry or claiming rollback (`BR-18`).
- **Normalized Uniqueness (`BR-01`, `BR-05`, `BR-16`):**
  `Student.NormalizedStudentNumber` and `Equipment.NormalizedIdentifier` store trimmed uppercase keys backed by unique indexes in PostgreSQL, matching domain/application validation.

## 6. Activity 4 Use Case & Traceability Documentation

See [docs/Activity4-Documentation.md](docs/Activity4-Documentation.md) for the updated Use Case Diagram, Use Case Catalog (`UC-01`–`UC-33`), and Traceability & Verification Evidence Matrix (`A01`–`A19`).

---

# Laboratory Activity 5 - API Integration and Acceptance Testing

**Student (Solo):** Tee, Kim Hie F. (`2024302101`)  
**Baseline Submission:** `lab4-submitted` (`1d29049`)  
**Completed Submission Tag:** `lab5-submitted`  

## 1. Solution Architecture & Separation of Concerns

In Activity 5, the application architecture evolves into a decoupled Client-Server model:
- **`EquipmentBorrowing.Api`:** ASP.NET Core REST API exposing 16 endpoints (`API-01` through `API-16`) under `/api/v1`. It hosts the Application layer and EF Core Infrastructure (`EquipmentBorrowingDbContext`) connected to PostgreSQL. It also provides automatic OpenAPI contract generation at `/openapi/v1.json` and controlled data reset at `POST /api/v1/testing/reset`.
- **`EquipmentBorrowing.Desktop`:** Avalonia MVVM Desktop application refactored to act strictly as an asynchronous HTTP client via `IEquipmentBorrowingApiClient`. All direct project references to `EquipmentBorrowing.Infrastructure`, EF Core, Npgsql, and SQL connection strings have been completely removed.
- **`EquipmentBorrowing.Tests`:** Complete test suite including unit tests, disposable PostgreSQL integration tests, and full end-to-end acceptance tests `T01`–`T08` executed via `WebApplicationFactory`.

## 2. Running the System

### Step 1: Start the Web API
From terminal:
```powershell
dotnet run --project src/EquipmentBorrowing.Api
```
The API starts on `http://localhost:5112` and hosts:
- OpenAPI Documentation: `http://localhost:5112/openapi/v1.json`
- Controlled Dataset Reset: `POST http://localhost:5112/api/v1/testing/reset`
- Health Check: `GET http://localhost:5112/api/v1/testing/health`

### Step 2: Start the Desktop Application
In a separate terminal (or Visual Studio instance):
```powershell
dotnet run --project src/EquipmentBorrowing.Desktop
```
The Desktop application loads configuration from `appsettings.json` (`Api:BaseUrl`: `http://localhost:5112`). If the API is unreachable at startup, the window displays an informative banner with a **Retry Connection** button without crashing.

## 3. Automated Acceptance Tests (`T01`–`T08`)

Run the complete test suite:
```powershell
dotnet test
```
All 19 tests (including all 8 acceptance tests `T01` through `T08`) execute automatically against the controlled dataset (`S1`–`S4`, `E1`–`E7`) with benchmark clock date `2026-11-10`.

## 4. Documentation and Traceability Matrix

See [docs/Activity5-Documentation.md](docs/Activity5-Documentation.md) for:
- Implementation Baseline Record
- Complete API Endpoint Catalog (`API-01` to `API-16`)
- API-to-Use-Case Traceability Matrix
- Test Execution Records (`T01`–`T08`) with observed results and verification evidence.

---

# Laboratory Activity 6 - Automated Verification and Regression Testing

**Student (Solo):** Tee, Kim Hie F. (`2024302101`)  
**Baseline Submission:** `lab5-submitted` (`c9a1a47`)  
**Completed Submission Tag:** `lab6-submitted`  

## 1. Test Infrastructure and Isolated PostgreSQL Fixtures

- **Test Project:** `tests/EquipmentBorrowing.Tests/EquipmentBorrowing.Tests.csproj` (xUnit + `Microsoft.AspNetCore.Mvc.Testing`).
- **Disposable Database Isolation:** `Lab6TestFixture` (`[Collection("Lab6Postgres")]`) creates, migrates, and drops an isolated PostgreSQL database (`equipment_borrowing_lab6`), leaving your main `equipment_borrowing` database untouched.
- **Deterministic Date (`D = 2026-11-10`):** Configured via `BenchmarkClockDate` and reset before every scenario/subcase via `POST /api/v1/testing/reset` (`S1`–`S4`, `E1`–`E7`) with independent fresh `DbContext` readbacks (`CreateFreshDbContext()`).
- **Secrets Protection:** PostgreSQL credentials are read from .NET User Secrets (`79c0898e-6498-434e-b445-f26d621c2941`) or `ConnectionStrings__Default` and never committed to Git.

## 2. Running the Automated Verification and Regression Suite

Run all 45 automated tests (Lab 1–4 unit/PostgreSQL tests, Lab 5 `T01`–`T08`, and all 22 Lab 6 scenarios `TC6-U01`–`U16` + `TC6-E01`–`E08` + OpenAPI & Desktop client checks):
```powershell
dotnet test
```

Run only the Lab 6 automated verification suite:
```powershell
dotnet test --filter "FullyQualifiedName~Lab6"
```

## 3. Manual Checks (`MA6-01`, `MA6-02`) and Documentation

See [docs/Activity6-Documentation.md](docs/Activity6-Documentation.md) for:
- Implementation Baseline Record (`lab5-submitted` -> `lab6-submitted`)
- Requirements Traceability Matrix (`UC-01`–`UC-09`, `UC-12`–`UC-16`) and `API-01`–`API-16` HTTP Coverage Table
- Test Execution Record for all 22 automated objectives (`TC6-U01`–`U16`, `TC6-E01`–`E08`) and manual checks (`MA6-01`, `MA6-02`)
- Defect and Regression Evidence (`DEF-01` and `DEF-02`, caught in `eef1bed`, fixed in `c8bf12d`, verified 45/45 passing)
- Limits of test doubles, automated results, and manual evidence.


