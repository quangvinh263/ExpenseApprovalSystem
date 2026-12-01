# Codebase Review: Expense Approval System

**Ngày review:** 2026-10-06  
**Phạm vi:** Domain, Application, Infrastructure, API và workflow
`Submit -> Approve/Reject -> MarkPaid`

## Review Summary

**Verdict:** REQUEST CHANGES

Các vấn đề Critical C1-C3 và Required Changes R1-R10 đã được xử lý trong phạm
vi test hiện tại.

## Critical Issues

Không còn issue Critical mở:

- **C1:** Actor identity lấy từ JWT claims; endpoint đã có authorization policies.
  Authentication end-to-end đã có `POST /api/auth/register` và
  `POST /api/auth/login` để phát hành access token.
- **C2:** Development seeding tách riêng, chỉ chạy trong Development, password
  được lấy từ cấu hình ngoài source và hash bằng `PasswordHasher<User>`.
- **C3:** Create kiểm tra requester/department, quyền sở hữu department và các
  invariant của expense trước khi insert.

## Required Changes

### R1. Draft gán approver role sớm — ĐÃ HOÀN TẤT

Draft không còn gán `CurrentApproverRole`; role chỉ được tính khi Submit.

### R2. State machine — ĐÃ HOÀN TẤT

[`ExpenseWorkflow`](../../src/Domain/Workflow/ExpenseWorkflow.cs) tập trung
status, transition và guard. Submit mô hình hóa checkpoint
`Draft -> Submitted -> PendingApproval`; các transition không hợp lệ bị chặn.

### R3. Hard-coded workflow values — ĐÃ HOÀN TẤT

Status, role, action và category constants đã được tập trung trong
[`ExpenseWorkflow`](../../src/Domain/Workflow/ExpenseWorkflow.cs), còn
database mapping vẫn dùng string theo schema.

### R4. Create-time validation — ĐÃ HOÀN TẤT

[`CreateExpenseCommandHandler`](../../src/Application/Expenses/CreateExpenseCommandHandler.cs)
kiểm tra requester/department active, department consistency, amount, category
và reason trước khi insert. Validation hiện nằm ở Application layer; chưa thêm
FluentValidation riêng vì không cần thiết cho phạm vi hiện tại.

### R5. RowVersion read/API contract — ĐÃ HOÀN TẤT

`GET /api/expenses/{id}` trả DTO có `RowVersion` dạng Base64 để client lấy
version mới nhất trước state-changing commands.

### R6. Error mapping — ĐÃ HOÀN TẤT

Global exception handler trong `Program.cs` chuẩn hóa `400`, `403`, `404`,
`409` và `500`. Một số try/catch cục bộ còn tồn tại nhưng không làm mất
mapping tập trung.

### R7. Append-only ApprovalHistory — ĐÃ HOÀN TẤT

`AppDbContext.SaveChangesAsync` từ chối entry `Modified` hoặc `Deleted` của
`ApprovalHistory`. Database trigger/permission là hardening tùy chọn.

### R8. Migration và async I/O — ĐÃ HOÀN TẤT

Startup dùng `MigrateAsync`; development seed được tách riêng, chỉ chạy khi
Development và có `DevelopmentSeed:Password`. Seeder dùng async query/write.

### R9. Logic workflow bị lặp — ĐÃ HOÀN TẤT

Transition status đã được tập trung trong Domain workflow. Validation approver
giữa Approve và Reject đã được tách thành
[`ApproverAuthorizationPolicy`](../../src/Application/Expenses/ApproverAuthorizationPolicy.cs)
dùng chung; handlers chỉ thực hiện orchestration và persistence.

### R10. Automated tests — ĐÃ HOÀN TẤT

Đã bổ sung:

- [`ExpenseApproval.Application.Tests`](../../tests/ExpenseApproval.Application.Tests/)
  với domain workflow và infrastructure `AppDbContext` tests.
- [`ExpenseApproval.Api.Tests`](../../tests/ExpenseApproval.Api.Tests/)
  với controller/API contract tests.

Infrastructure tests bao phủ truy vấn không tracking, cấu hình `RowVersion`
concurrency token và guard append-only của `ApprovalHistory`. API tests bao phủ
`201 Created`, `400 Bad Request`, `403 Forbidden`, `404 Not Found`,
`409 Conflict` và xác nhận `RequesterId` lấy từ JWT claim.

## Verification Story

- **Build:** Đạt — solution build thành công với 0 warning và 0 error.
- **Tests:** Đạt — 13 tests pass, gồm domain, infrastructure và API controller
  tests.
- **Security:** Đạt ở mức workflow hiện tại — JWT, policies, actor claims và
  development-only hashed seed đã được áp dụng.
- **Architecture:** Đạt — state machine ở Domain và approver policy dùng chung
  ở Application.
- **Performance:** Đạt ở mức hiện tại — workflow dùng async và `AsNoTracking`,
  chưa có list endpoint tạo N+1.

## Receipt Upload Security Review

Các issue của feature Receipt Upload đã được xử lý:

- IDOR: Application kiểm tra actor active, requester hoặc elevated user cùng
  department trước upload/download.
- Receipt không còn được public qua `UseStaticFiles()`; download đi qua endpoint
  có authorization.
- File mới được cleanup nếu persistence thất bại; storage cũng cleanup partial
  file khi copy bị lỗi.
- `IFormFile` chỉ tồn tại ở API boundary; Application nhận `Stream` và metadata.
- Validation kiểm tra declared content type, magic bytes và giới hạn 5 MB.
- Multipart request có server-level limit khoảng 6 MB để chứa multipart overhead.
- Đã bổ sung application, infrastructure và API tests cho authorization,
  signature, boundary size, workflow status, cleanup và private download.

Giữ nguyên có chủ ý:

- Không thêm client-provided `RowVersion`/`If-Match`; handler vẫn dùng
  optimistic concurrency version đọc từ DB theo contract hiện tại.
- Object storage, antivirus, retention và production cleanup policy nằm ngoài
  phạm vi task này.

## Open Follow-up

1. Cân nhắc chuyển migration execution sang deployment pipeline production.

## Optional Improvements

- Đã thêm endpoint `GET /api/expenses/{id}/history`, trả về lịch sử audit theo
  thứ tự thời gian tăng dần và yêu cầu policy `ExpenseCreator`.
- Thêm idempotency/rate limiting cho command state-changing.
- Thêm structured logging và correlation ID.

## What's Done Well

- Controller không gọi trực tiếp `AppDbContext`.
- MediatR command/handler nằm ở Application.
- Submit/Approve/Reject/MarkPaid đều tạo `ApprovalHistory`.
- Handler dùng `CancellationToken`.
- Query dùng `AsNoTracking()` trước khi clone record.
- Có optimistic concurrency với `RowVersion`.
- Sai trạng thái ánh xạ thành `409`.
- Mark Paid dùng `StatusCode(403)`.
- Hướng phụ thuộc Domain -> Application -> Infrastructure được giữ đúng.

## Budget Management Slice 2 Review

**Status:** Implemented and verified

- Added database-side department/project expense aggregation using the approved
  status and ownership filters. Application receives typed totals and computes
  `RemainingBudget`; no expense rows are materialized for aggregation.
- Added department budget upsert/read handlers with active actor checks,
  department-scoped Manager/TeamLead reads, audit fields, and `uint` RowVersion
  checks.
- Added Project create/update/soft-delete/list/detail handlers, case-sensitive
  trimmed Code behavior, actor audit fields, and RowVersion checks.
- Added `BudgetsController` and `ProjectsController` with role policies and
  JWT-claim-derived actor IDs. Controllers dispatch through MediatR and do not
  access `AppDbContext`.
- Infrastructure maps only the named DepartmentBudget composite-key and
  Project Code unique-index violations, plus EF concurrency failures, to
  conflict exceptions. Other database errors are not translated to 409.
- Added authenticated HTTP tests using a Testing-only host, fake
  `IApplicationDbContext`, and test authentication. Testing skips startup
  migrations and does not connect to developer PostgreSQL.
- No Slice 2 schema migration was needed; Slice 1 already contains the required
  persistence schema.

### Slice 2 Verification

- `dotnet build .\ExpenseApproval.slnx --no-restore`: passed, 0 warnings/errors.
- `dotnet test .\ExpenseApproval.slnx`: passed, 78 tests (54 Application,
  24 API), 0 failed.
- Clean Architecture check: no EF Core, Npgsql, `DbSet`, or `IQueryable`
  references found in `src/Application`.
- Budget enforcement during expense submission was out of scope for Slice 2 and
  is implemented in the Slice 3 section below.

## Budget Management Slice 3 Review

**Status:** Implemented; automated checks pass

- `CreateExpenseCommand` accepts nullable `ProjectId`; creation requires a
  matching, active, non-deleted Project when supplied. Expense details now
  return `ProjectId`.
- Submit and Approve validate the selected budget pool inside a typed
  `SERIALIZABLE` transaction. Approve excludes the current pending request
  from committed totals; rejected expenses release funds through status-based
  aggregation.
- Department and Project ceiling changes use the same transaction boundary and
  reject amounts below current committed plus spent obligations.
- Infrastructure maps PostgreSQL SQLSTATE `40001` and EF optimistic concurrency
  failures to conflict exceptions; unrelated persistence failures remain
  explicit.
- API contracts expose `ProjectId` and map budget/project business failures to
  `422`, while existing malformed-input and conflict mappings remain intact.
- Application tests cover exact/over-budget boundaries, missing budgets,
  inactive Projects, Approve self-exclusion, rejection release, simultaneous
  submissions, ceiling safeguards, transaction error translation, and
  aggregate exclusion. API tests exercise isolated HTTP workflows for both
  budget pools and verify `422` without partial writes.
- Clean Architecture check: no EF Core, Npgsql, or `IQueryable` references are
  present in `src/Application`; Infrastructure owns EF transaction mechanics.
- Tests use isolated in-memory/stateful test persistence and do not connect to
  developer PostgreSQL or invoke startup migrations. PostgreSQL SSI behavior
  has not been exercised against a live PostgreSQL instance in this task.

### Slice 3 Verification

- `dotnet build .\ExpenseApproval.slnx --no-restore`: passed with 0 warnings
  and 0 errors.
- `dotnet test .\ExpenseApproval.slnx --no-restore`: passed, 106 tests
  (76 Application and 30 API), 0 failed.
