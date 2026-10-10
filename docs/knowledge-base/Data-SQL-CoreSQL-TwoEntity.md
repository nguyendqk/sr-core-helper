# CoreSQL&lt;TEntityFrom, TEntityTo, DBContextRead, DBContextWrite&gt;

> Nguon: `FTELSRCore.Shared/Data/SQL/Core/CoreSQLTenant.cs`
> Loai: abstract partial class (generic, 4 type parameter) - implement `ICoreSQL<TEntityFrom, DBContextRead, DBContextWrite>`
> Cap nhat theo code hien tai (chua commit)

> [!NOTE]
> **Cap nhat gan day** - Source da thay doi so voi ban tai lieu truoc; cac thay doi da duoc doi chieu truc tiep voi `CoreSQLTenant.cs`, `ICoreSQL.cs`, `SortOption.cs`, `CoreSQLWriteHelper.cs`, `ProjectToExtensions.cs` (`WhereReplacerVisitor`) va `SqlResiliencePolicyFactory.cs`:
> 1. `IsExecuteNonQueryAsync` tra `true` khi `rowsAffected != 0` (truoc la `> 0`), nen proc co `SET NOCOUNT ON` (Dapper tra `-1`) khong con bi bao `false`; `cancellationToken` gio duoc truyen xuong Dapper qua `CommandDefinition`. Van **khong** qua Polly (co chu dich: chay trong transaction cua caller).
> 2. `FindByIdAsync` gio tra `null` neu ban ghi da xoa mem (`TEntityTo` co cot `IsDeleted = true`; khong co cot `IsDeleted` thi bo qua, khong loi) qua `CoreSQLWriteHelper.IsSoftDeleted`.
> 3. 4 overload `IEnumerable<TEntityFrom>` (`CreateAsync`/`UpdateAsync`) materialize 1 lan o dau ham (`entities as IReadOnlyCollection<TEntityFrom> ?? entities?.ToList()`), khong con duyet nhieu lan.
> 4. Moi lenh ghi (8 cho) di qua `CoreSQLWriteHelper.SaveAsync(context, _pipelineWrite, _logger, auditLog, ct)`: (a) neu `context.Database.CurrentTransaction != null` (transaction do caller quan ly) thi **khong** retry (bo qua ca pipeline), goi `SaveChangesAsync` truc tiep; (b) `DbUpdateConcurrencyException` duoc bat, ghi log `FailLogic` va tra `0` (truoc la nem ra). Exception khac van noi len. `try/catch` nay nam trong `CoreSQLWriteHelper.cs`, khong nam trong `CoreSQLTenant.cs`.
> 5. `UpdateAsync`/`UpdateRange` dung `CoreSQLWriteHelper.ApplyUpdate`/`ApplyUpdateRange`: van danh dau `Modified` toan bo nhung **giu nguyen** cac cot `Created*` (`CreatedUser`, `CreatedDate`, `CreatedUserCode`, `CreatedUserOrganization`, `CreatedUserRegionId`, `CreatedUserLocationId`, `CreatedUserBranchId`) neu `TEntityTo` co cac cot do.
> 6. Cac ham `Find*` (`FindOneAsync`, `FindOneSortDeletedAsync`, `FindAllAsync`, `FindAllSortDeletedAsync`, ca ban `TDto` va ban `TEntityFrom`) co tham so moi `sorting` (dat **truoc** `cancellationToken`); ban `<TDto>` con co `selector` (dat **truoc** `sorting`), duoc dich sang `TEntityTo` bang `TranslateSelector` roi `Select` xuong SQL. Thu tu tham so moi: `filters, [isDeleted], [selector], sorting, cancellationToken`. Ap dung ca trong `ICoreSQL`. Day la **thay doi pha vo tuong thich nguon** voi caller truyen `cancellationToken` theo vi tri (xem muc 3, van de 35).
> 7. Kieu moi `SortOption` / `SortBuilder<T>` (`SortOption.cs`): vi du `s => s.Desc(x => x.CreatedDate).Asc(x => x.Id)`; co `Asc`, `Desc`, `By(string, bool)`, `Parse(string)`.
> 8. Luong ghi cua `SqlResiliencePolicyFactory`: retry ghi **chi** voi `WriteSafeRetrySqlErrors = {233, 1205, 40613, 49918, 49919, 49920}`; **khong con** retry `-1`, `64` va **khong** retry `SocketException` o luong ghi. Circuit breaker van dung `ConnectionLevelSqlErrors`.
>
> **Luu y so dong**: cac so dong tham chieu dang `CoreSQLTenant.cs:NNN` o cac cho chua duoc cap nhat co the lech so voi code hien tai - hay tim theo **ten ham**. Muc 2.5 tro di va muc 3 da duoc danh lai so dong theo code hien tai; muc 2.1 - 2.4 (dong 40-255) khong doi.

---

## 1. Tong quan

`CoreSQL<TEntityFrom, TEntityTo, DBContextRead, DBContextWrite>` la lop base repository truu tuong cho tang truy cap du lieu SQL Server, tach doi ngu canh doc/ghi (CQRS-style: `DBContextRead` va `DBContextWrite`), ket hop EF Core (truy van LINQ) va Dapper (raw SQL). Diem khac biet duy nhat so voi `CoreSQL<TEntity, DBContextRead, DBContextWrite>` (3 type parameter, trong `CoreSQL.cs`) la lop nay lam viec voi **hai kieu entity**: `TEntityFrom` la kieu o tang domain/service (kieu vao - ra cua moi API public), con `TEntityTo` la kieu thuc su duoc EF Core dung de truy van/ghi bang (`Set<TEntityTo>()` tai `CoreSQLTenant.cs:283, 328, 720, 775, ...`). Moi lan doc/ghi deu di kem mot buoc **anh xa (mapping/projection) theo ten thuoc tinh bang reflection / expression tree**.

> [!WARNING]
> **Ten file gay hieu nham - lop nay KHONG co logic multi-tenant.**
> Ket qua grep chuoi `enant` tren toan bo `CoreSQLTenant.cs` la **0 ket qua**. Trong toan file khong co: tenant id, tenant column, tenant context, tenant resolver, global query filter theo tenant, hay bat ky doan code loc du lieu theo don vi thue nao. Tu `Tenant` chi ton tai o **ten file**, khong ton tai o ten class (`CoreSQL`, dong 17), ten region (`BaseSQLRepository Tồn tại <TEntityFrom, TEntityTo>`, dong 15), hay bat ky thanh vien nao.
> Vai tro thuc te cua `TEntityFrom`/`TEntityTo` la **mapping entity nguon sang entity dich**, duoc xac nhan boi:
> - `CoreSQLTenant.cs:699-700` - `ProjectToExtensions.MapUsingExpression<TEntityFrom, TEntityTo>(entity)` khi ghi.
> - `CoreSQLTenant.cs:299` - `result?.ProjectTo<TEntityTo, TEntityFrom>()` khi doc.
> - `CoreSQLTenant.cs:334-335` - `filters.ReplaceParameters<TEntityFrom, TEntityTo>()` de dich bieu thuc loc tu kieu nguon sang kieu dich; `CoreSQLTenant.cs:1175-1176` - `TranslateSelector` dich `selector` bang cung `WhereReplacerVisitor`.
> - Chinh XML doc trong `CoreSQL.cs:339-342` mo ta lop nay la "lớp CoreSQL&lt;TEntityFrom, TEntityTo,...&gt; (ánh xạ TEntityFrom -&gt; TEntityTo)". Luu y: doan XML doc do (o `CoreSQL.cs`) van noi `sorting` la delegate khong the dich cho lop 4 type parameter - **da loi thoi** so voi `CoreSQLTenant.cs` hien tai, vi lop nay da ho tro `sorting` bang `SortBuilder<TEntityFrom>` ap dung theo ten tren metadata EF cua `TEntityTo`.

Lop nay la `abstract partial`, khong the khoi tao truc tiep; repository nghiep vu phai ke thua. Trong repo hien tai **khong tim thay lop con nao ke thua lop nay** (grep `: CoreSQL<` khong co ket qua ngoai worktree).

### 1.1 Pham vi chuc nang

| Lam duoc | Khong lam duoc |
|---|---|
| Truy van raw SQL / stored procedure qua Dapper, tra ve 1 dong, nhieu dong, hoac 1 gia tri scalar (`CoreSQLTenant.cs:73, 125, 175`) | **Khong co bat ky logic multi-tenant nao** (grep `enant` = 0 ket qua). Khong loc theo tenant, khong resolve tenant context |
| Thuc thi lenh non-query (INSERT/UPDATE/DELETE raw SQL) tren `DbConnection` + `DbTransaction` do caller cung cap (`CoreSQLTenant.cs:226`) | **Khong co API Delete / Remove / SoftDelete nao** (grep `delete`, `remove` chi ra `const IsDeleted` va `isDeleted` param) |
| Tim theo khoa chinh qua `FindAsync` tren `DBContextRead` (`CoreSQLTenant.cs:283-284`); tra `null` neu ban ghi da xoa mem (`CoreSQLTenant.cs:291, 295`) | Khong ho tro phan trang (`Skip`/`Take`), khong co `CountAsync`, `AnyAsync`, `ExistsAsync` |
| Loc bang mang `Expression<Func<TEntityFrom, bool>>[]`, tu dong dich sang `Expression<Func<TEntityTo, bool>>[]` (`CoreSQLTenant.cs:334-337`) | Cac `filters` duoc ghep bang AND (`Where` lien tiep), khong ho tro OR o cap API nay; `WhereReplacerVisitor` chi thay tham so khi truy cap thanh vien truc tiep tren tham so lambda |
| Sap xep (`sorting`) tren moi ham `Find*` (tru `FindByIdAsync`): `s => s.Desc(x => x.CreatedDate).Asc(x => x.Id)` hoac `s => s.Parse("createdDate desc, id")`; viet tren `TEntityFrom` nhung ten duoc kiem tra va ap dung tren metadata EF cua `TEntityTo` (`CoreSQLTenant.cs:340, 390, 433, 479, 526, 576, 619, 665`; `SortOption.cs:98-144`) | Sorting chi khop theo **ten** thuoc tinh: `TEntityTo` phai co thuoc tinh cung ten (khong co thi tieu chi bi **bo qua am tham**, khong bao loi). Chi sap xep theo thuoc tinh scalar duoc map trong EF (`entityType.GetProperties()`), khong sap xep theo navigation / bieu thuc tinh toan |
| Chieu (projection) `selector: Expression<Func<TEntityFrom, TDto>>` o cac ham `<TDto>`: dich sang `Expression<Func<TEntityTo, TDto>>` bang `TranslateSelector` (`CoreSQLTenant.cs:1175-1176`) roi `Select` thang xuong SQL (chi lay cac cot can dung) | `TranslateSelector` map theo **ten** thuoc tinh, **khong ho tro lambda long nhau** ben trong selector (xem muc 3, van de 36). `selector = null` thi lay ca `TEntityTo` roi `ProjectTo<TEntityTo, TDto>` trong bo nho nhu cu |
| Loc "soft delete" theo cot `IsDeleted` qua tham so `isDeleted` (`CoreSQLTenant.cs:330, 380, 516, 566`) | Khong tu dong loai bo ban ghi da xoa mem: `FindOneAsync` va `FindAllAsync` (khong co hau to `SortDeleted`) **khong loc `IsDeleted`**. Rieng `FindByIdAsync` **co** loai ban ghi xoa mem (tra `null`) nhung khong the dung de lay ban ghi xoa mem |
| Insert / Update mot doi tuong hoac danh sach, co hoac khong co `DBContextWrite` do caller truyen vao (8 overload `CreateAsync`/`UpdateAsync`). Update giu nguyen cac cot `Created*` neu `TEntityTo` co cac cot do (`CoreSQLWriteHelper.cs:36-47`); cac overload `IEnumerable` materialize `entities` 1 lan o dau ham (`CoreSQLTenant.cs:802, 872, 1050, 1119`) | Khong tu mo/commit/rollback transaction. Khong co `BeginTransactionAsync`, khong co `SaveChangesAsync` rieng le |
| Chuyen tiep `AuditModel` sang `WriteDbContext.SaveChangesAsync(audit, ...)` (`WriteDbContext.cs:75`). Tac dung thuc te cua `auditLog` la **dien cac cot audit tren chinh ban ghi** (`IsDeleted`, `CreatedUser/CreatedDate/...`, `ModifiedUser/ModifiedDate/...`) qua `OnBeforeSaveChanges`, va **chi voi entity implement `IBaseEntitySQL`** (`WriteDbContext.cs:129-184`) | **Khong sinh audit trail (ban ghi audit log) nao.** `DetectChangesAudit` luon `return []` - toan bo than ham thu thap thay doi bi comment voi nhan `NOT SUPPORT` (`WriteDbContext.cs:201-353`), nen `DispatchAuditLog` luon thoat ngay (`WriteDbContext.cs:373-378`). Truyen `auditLog` khac `null` **khong** tao them ban ghi audit o bat ky dau |
| Chuyen tiep `DomainEvents` tu `TEntityFrom` sang `TEntityTo` khi ca hai implement `IAggregate` (`CoreSQLTenant.cs:710-713`) | Khong tu publish domain event; viec publish do `WriteDbContext.DispatchDomainEvents` thuc hien va **chi khi `SaveChangesAsync` tra ve `> 0`** (`WriteDbContext.cs:88-91`). Ngoai ra `DispatchDomainEvents` chi thu event tu `ChangeTracker.Entries<Aggregate>()` - **lop truu tuong `Aggregate`, khong phai interface `IAggregate`** (`WriteDbContext.cs:421`); entity chi implement `IAggregate` ma khong ke thua `Aggregate` se **khong bao gio duoc publish** |
| | **Khong bao ve `ChangeTracker` cua `context` do caller truyen vao**: sau moi lan `SaveChangesAsync` thanh cong, `DispatchDomainEvents` goi `ChangeTracker.Clear()` (`WriteDbContext.cs:433`) - xoa sach toan bo entity dang duoc theo doi tren context dung chung, ke ca entity khong lien quan den lan ghi nay |
| Bao boc moi lenh doc bang `_pipelineRead` va moi `SaveChangesAsync` bang `_pipelineWrite` (Polly `ResiliencePipeline`), qua `CoreSQLWriteHelper.SaveAsync` (`CoreSQLWriteHelper.cs:83-112`). Bat `DbUpdateConcurrencyException`, ghi log va tra `0` | **`IsExecuteNonQueryAsync` KHONG duoc bao boc bang Polly** (`CoreSQLTenant.cs:245` goi truc tiep `context.ExecuteAsync`, co chu dich de chay trong transaction cua caller). **Khi `context.Database.CurrentTransaction != null`, `SaveAsync` cung bo qua `_pipelineWrite`** (khong retry, khong circuit breaker) (`CoreSQLWriteHelper.cs:94-98`) |
| Ghi log nghiep vu qua `_logger.FailLogic(...)` khi guard clause chan input; ghi log `FailLogic` khi gap xung dot concurrency (`CoreSQLWriteHelper.cs:108`) | Khong co `try/catch` nao trong `CoreSQLTenant.cs`; `try/catch` duy nhat nam trong `CoreSQLWriteHelper.SaveAsync` va **chi bat `DbUpdateConcurrencyException`**. Moi exception khac cua EF Core / Dapper / Polly (ke ca `DbUpdateException`, `SqlException`) deu nem ra ngoai |
| | Khong validate noi dung raw SQL (chi kiem tra rong/trang). Khong chong SQL injection |
| | Khong co cache. `MapUsingExpression` compile lai expression tree cho **tung** entity moi lan goi (`ProjectToExtensions.cs:185`) |

### 1.2 Dependency

| Thanh phan | Muc dich su dung |
|---|---|
| `ILogger<CoreSQL<TEntityFrom, TEntityTo, DBContextRead, DBContextWrite>>` (`CoreSQLTenant.cs:28`) | Ghi log guard clause qua extension `FailLogic` (`LoggerExtensions.cs:358`), category `BIZ_LOGIC`, `EventId = 107`. **Muc log la `LogLevel.Information`** (`LoggerExtensions.cs:179-182`), khong phai `Warning`/`Error` - moi guard clause "am tham tra ve 0/null" se bi mat neu minimum level cua he thong tu `Warning` tro len |
| `Lazy<IDapperSQLDBContext>` (`CoreSQLTenant.cs:34`) | Thuc thi raw SQL / stored procedure. Moi lenh mo mot `SqlConnection` moi roi giai phong (`DapperSQLDBContext.cs:8-16`) |
| `Lazy<IDbContextFactory<DBContextRead>>` (`CoreSQLTenant.cs:36`) | Tao `DBContextRead` cho tung lan doc bang EF Core |
| `Lazy<IDbContextFactory<DBContextWrite>>` (`CoreSQLTenant.cs:38`) | Tao `DBContextWrite` cho cac overload `CreateAsync`/`UpdateAsync` khong nhan `context` |
| `ResiliencePipeline _pipelineRead` (`CoreSQLTenant.cs:30`) | Polly pipeline cho luong doc. Cau hinh mau: circuit breaker 60%/5 request/10s, break 20s + retry 3 lan exponential + jitter (`SqlResiliencePolicyFactory.cs:75-162`) |
| `ResiliencePipeline _pipelineWrite` (`CoreSQLTenant.cs:32`) | Polly pipeline cho luong ghi (chi duoc dung qua `CoreSQLWriteHelper.SaveAsync`, va **bi bo qua** khi `context` dang trong transaction cua caller). Cau hinh mau: circuit breaker 50%/10 request/15s, break 60s (CB tinh theo `ConnectionLevelSqlErrors`: `-1, 64, 233, 40613, 49918, 49919, 49920`, hoac `SocketException`) + retry **1 lan** (300ms, exponential + jitter) **chi** voi `WriteSafeRetrySqlErrors = {233, 1205, 40613, 49918, 49919, 49920}` - la cac loi chac chan chua thuc thi hoac da bi server rollback. **Khong** retry `-1`, `64` (mat ket noi giua chung, co the da commit -> ghi trung), `-2` (timeout) va **khong** retry `SocketException` hay loi khong boc tach duoc `SqlException` o luong ghi (`SqlResiliencePolicyFactory.cs:44-52, 58-67, 170-229, 241-259`) |
| `CoreSQLWriteHelper` (`internal static`, `CoreSQLWriteHelper.cs:13`) | Dung chung cho `CoreSQL<TEntity,...>` va lop nay: `SaveAsync` (retry/bo qua retry theo transaction + bat `DbUpdateConcurrencyException`, `:83-112`), `ApplyUpdate`/`ApplyUpdateRange` (danh dau `Modified` nhung giu cot `Created*`, `:36-59`), `IsSoftDeleted` (`:65-71`) |
| `SortOption` / `SortBuilder<T>` (`SortOption.cs:16, 156`) | Mo ta tieu chi sap xep (`sorting`) cua cac ham `Find*`; `SortOptionExtensions.ApplySorting` (`SortOption.cs:98-144`) kiem tra ten tren metadata EF cua `TEntityTo` va dich xuong SQL bang `EF.Property` |
| `ProjectToExtensions.WhereReplacerVisitor<TFrom, TTo>` (`ProjectToExtensions.cs:392-426`) | Dung cho `filters` (qua `ReplaceParameters`) **va** `selector` (qua `TranslateSelector`, `CoreSQLTenant.cs:1175-1176`): thay tham so lambda bang tham so `TEntityTo` va doi cac truy cap thanh vien truc tiep tren tham so sang `Expression.PropertyOrField(_parameter, ten)` |
| `ProjectToExtensions.ProjectTo<TEntity, TDto>` (`ProjectToExtensions.cs:27, 76`) | Anh xa ket qua doc (`TEntityTo` -> `TEntityFrom`/`TDto`) bang reflection `PropertyInfo.SetValue`. Chi copy thuoc tinh cung ten, ghi duoc va khong danh dau `[NoMap]` (`ProjectToExtensions.cs:47-52`). **Khong kiem tra kieu** truoc khi `SetValue` - sai kieu se nem exception va bi `catch` bo qua. Yeu cau kieu dich co constructor khong tham so (`Activator.CreateInstance`, `:29` va `:92`) |
| `ProjectToExtensions.MapUsingExpression<TFrom, TTo>` (`ProjectToExtensions.cs:138`) | Anh xa entity truoc khi ghi (`TEntityFrom` -> `TEntityTo`) bang expression tree compile |
| `ProjectToExtensions.ReplaceParameters<TFrom, TTo>` (`ProjectToExtensions.cs:347`) | Dich mang bieu thuc loc tu tham so kieu `TEntityFrom` sang `TEntityTo` (dung `WhereReplacerVisitor`, `ProjectToExtensions.cs:392`); goi tai `CoreSQLTenant.cs:334-335, 384-385, 427-428, 473-474, 520-521, 570-571, 613-614, 659-660` |
| `CollectionHelpers.IsNullOrEmpty<T>` (`CollectionHelpers.cs:14`) | Kiem tra danh sach null/rong |
| `IAggregate` / `IDomainEvent` (`Abstractions/Aggregate.cs:5`) | Chuyen tiep `List<IDomainEvent>` giua entity nguon va entity dich |
| `AuditModel` - `record`, namespace `FTELSRCore.Models.Audits` (`Models/Audits/AuditModel.cs:3`) | Thong tin nguoi thuc hien (`Ip`, `Device`, `Method`, `Address`, `CreatorInfo`), truyen xuong `WriteDbContext.SaveChangesAsync`. Chi `CreatorInfo.Name/Code/Organization` duoc dung thuc te (`WriteDbContext.cs:139-146`); `Ip`, `Device`, `Method`, `Address` **khong duoc doc o dau** trong duong ghi SQL (chi xuat hien trong doan code da bi comment `NOT SUPPORT`) |
| `Dapper` (`DynamicParameters`, `SqlMapper.ExecuteAsync`) | Tham so hoa va thuc thi raw SQL |
| `Microsoft.EntityFrameworkCore` (`EF.Property<bool>`, `AsNoTracking`, `FindAsync`) | Truy van LINQ, doc thuoc tinh shadow/`IsDeleted` |

### 1.3 Danh muc API

| API | Nhom | Mo ta ngan |
|---|---|---|
| `CoreSQL(...)` | Constructor | `protected`, nhan 6 dependency, chi gan field, khong validate |
| `FindOneWithScriptAsync<TDto>` | Raw SQL - doc | Tra ve 1 dong dau tien, mapping bang Dapper |
| `FindAllWithScriptAsync<TDto>` | Raw SQL - doc | Tra ve `IEnumerable<TDto>` |
| `FindOneWithScalarScriptAsync<TDto>` | Raw SQL - doc | Tra ve 1 gia tri scalar (`ExecuteScalarAsync`) |
| `IsExecuteNonQueryAsync(scriptSQLQuery, DbConnection, DbTransaction, DynamicParameters, commandTimeout, commandType, cancellationToken)` | Raw SQL - ghi | Thuc thi lenh non-query tren connection + transaction do caller cung cap; `true` khi `rowsAffected != 0`; `cancellationToken` duoc truyen xuong Dapper |
| `FindByIdAsync(object id, cancellationToken)` | EF Core - doc | Tim theo khoa chinh; tra `null` neu khong tim thay **hoac** ban ghi da xoa mem (`IsDeleted = true`) |
| `FindOneSortDeletedAsync<TDto>(filters, isDeleted = false, selector = null, sorting = null, cancellationToken)` | EF Core - doc | 1 ban ghi, loc `IsDeleted`, tra ve `TDto` (selector xuong SQL, hoac `ProjectTo` trong bo nho) |
| `FindOneSortDeletedAsync(filters, isDeleted = false, sorting = null, cancellationToken)` | EF Core - doc | 1 ban ghi, loc `IsDeleted`, tra ve `TEntityFrom` |
| `FindOneAsync<TDto>(filters, selector = null, sorting = null, cancellationToken)` | EF Core - doc | 1 ban ghi, **khong** loc `IsDeleted`, tra ve `TDto` |
| `FindOneAsync(filters, sorting = null, cancellationToken)` | EF Core - doc | 1 ban ghi, **khong** loc `IsDeleted`, tra ve `TEntityFrom` |
| `FindAllSortDeletedAsync<TDto>(filters, isDeleted = false, selector = null, sorting = null, cancellationToken)` | EF Core - doc | Danh sach, loc `IsDeleted`, tra ve `List<TDto>` |
| `FindAllSortDeletedAsync(filters, isDeleted = false, sorting = null, cancellationToken)` | EF Core - doc | Danh sach, loc `IsDeleted`, tra ve `List<TEntityFrom>` |
| `FindAllAsync<TDto>(filters, selector = null, sorting = null, cancellationToken)` | EF Core - doc | Danh sach, **khong** loc `IsDeleted`, tra ve `List<TDto>` |
| `FindAllAsync(filters, sorting = null, cancellationToken)` | EF Core - doc | Danh sach, **khong** loc `IsDeleted`, tra ve `List<TEntityFrom>` |

Trong cac chu ky tren: `filters` la `Expression<Func<TEntityFrom, bool>>[]`; `selector` la `Expression<Func<TEntityFrom, TDto>>`; `sorting` la `Func<SortBuilder<TEntityFrom>, SortBuilder<TEntityFrom>>`. `TranslateSelector` la ham `private static` (khong thuoc danh muc API public, khong co trong `ICoreSQL`).
| `CreateAsync(TEntityFrom, AuditModel, CancellationToken)` | EF Core - ghi | Insert 1 ban ghi, tu tao context, tra ve `int` (moi lenh ghi trong nhom `CreateAsync`/`UpdateAsync` deu qua `CoreSQLWriteHelper.SaveAsync`) |
| `CreateAsync(TEntityFrom, DBContextWrite, AuditModel, CancellationToken)` | EF Core - ghi | Insert 1 ban ghi tren context ngoai, tra ve tuple `(int Result, TEntityFrom Data)` |
| `CreateAsync(IEnumerable<TEntityFrom>, AuditModel, CancellationToken)` | EF Core - ghi | Insert nhieu ban ghi, tu tao context, tra ve `int` |
| `CreateAsync(IEnumerable<TEntityFrom>, DBContextWrite, AuditModel, CancellationToken)` | EF Core - ghi | Insert nhieu ban ghi tren context ngoai, tra ve tuple |
| `UpdateAsync(TEntityFrom, AuditModel, CancellationToken)` | EF Core - ghi | Update 1 ban ghi, tu tao context, tra ve `int` |
| `UpdateAsync(TEntityFrom, DBContextWrite, AuditModel, CancellationToken)` | EF Core - ghi | Update 1 ban ghi tren context ngoai, tra ve tuple |
| `UpdateAsync(IEnumerable<TEntityFrom>, AuditModel, CancellationToken)` | EF Core - ghi | Update nhieu ban ghi, tu tao context, tra ve `int` |
| `UpdateAsync(IEnumerable<TEntityFrom>, DBContextWrite, AuditModel, CancellationToken)` | EF Core - ghi | Update nhieu ban ghi tren context ngoai, tra ve tuple |

Tong: **1 constructor + 21 method public** (dung bang so luong thanh vien khai bao trong `ICoreSQL.cs`, 21 method).

---

## 2. Chi tiet API

### 2.1 CoreSQL (constructor)

**Signature**

```csharp
protected CoreSQL(
    ILogger<CoreSQL<TEntityFrom, TEntityTo, DBContextRead, DBContextWrite>> logger,
    Lazy<IDapperSQLDBContext> dapperDbContext,
    Lazy<IDbContextFactory<DBContextRead>> contextRead,
    Lazy<IDbContextFactory<DBContextWrite>> contextWrite,
    ResiliencePipeline pipelineRead, ResiliencePipeline pipelineWrite)
```

Rang buoc generic (`CoreSQLTenant.cs:19-22`):

```csharp
where TEntityFrom : class
where TEntityTo : class
where DBContextRead : ReadDbContext<DBContextRead>
where DBContextWrite : WriteDbContext<DBContextWrite>
```

**Muc dich** - Gan 6 dependency vao field `private readonly` (`CoreSQLTenant.cs:46-57`). Khong lam gi khac.

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `logger` | `ILogger<CoreSQL<...>>` | Co | Khong validate (khong null-check) | Khong co |
| `dapperDbContext` | `Lazy<IDapperSQLDBContext>` | Co | Khong validate | Khong co |
| `contextRead` | `Lazy<IDbContextFactory<DBContextRead>>` | Co | Khong validate | Khong co |
| `contextWrite` | `Lazy<IDbContextFactory<DBContextWrite>>` | Co | Khong validate | Khong co |
| `pipelineRead` | `ResiliencePipeline` | Co | Khong validate | Khong co |
| `pipelineWrite` | `ResiliencePipeline` | Co | Khong validate | Khong co |

**Output** - Khong co (constructor).

**Dieu kien xu ly** - Khong co nhanh re. 6 phep gan tuan tu (`CoreSQLTenant.cs:46-57`).

**Side effect** - Thay doi state noi bo cua doi tuong (gan field). Khong ghi DB, khong ghi log.

**Error handling** - Khong co `try/catch`. Vi khong null-check, truyen `null` se khong loi tai day nhung se gay `NullReferenceException` o lan goi method dau tien.

**Khi nao NEN dung** - Goi tu constructor cua repository con qua `: base(...)`, voi cac dependency lay tu DI container.

**Khi nao KHONG dung** - Khong the goi truc tiep (`abstract` + `protected`).

**Gioi han** - Khong validate dependency; loi cau hinh DI chi bieu hien tai runtime khi goi method. `Lazy<T>` nghia la connection/DbContext chi duoc khoi tao o lan truy cap `.Value` dau tien.

---

### 2.2 FindOneWithScriptAsync&lt;TDto&gt;

**Signature**

```csharp
public virtual async Task<TDto> FindOneWithScriptAsync<TDto>(
    string scriptSQLQuery,
    DynamicParameters parameters,
    int commandTimeout = 30,
    CommandType commandType = CommandType.Text,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Thuc thi `scriptSQLQuery` qua Dapper `QueryFirstOrDefaultAsync<TDto>` va tra ve dong dau tien duoc anh xa sang `TDto` (`CoreSQLTenant.cs:99-109` -> `DapperSQLDBContext.cs:64-87`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `scriptSQLQuery` | `string` | Co | `string.IsNullOrWhiteSpace` -> log + `return default` (`CoreSQLTenant.cs:82-87`). **Khong** validate cu phap, khong whitelist, khong chong injection | Khong co |
| `parameters` | `DynamicParameters` | Khong (co the `null`) | Khong validate; truyen thang cho Dapper | Khong co |
| `commandTimeout` | `int` | Khong | Khong validate (khong chan gia tri am hoac 0) | `30` |
| `commandType` | `CommandType` | Khong | Chi phan biet `CommandType.Text` va cac gia tri con lai (`CoreSQLTenant.cs:89-96`) | `CommandType.Text` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` ngay dau ham (`CoreSQLTenant.cs:80`) | `default` |

**Output** - `Task<TDto>`.
- Script rong/trang: tra ve `default` cua `TDto` (`null` neu `TDto` la reference type, `0`/`false`/struct rong neu la value type) - `CoreSQLTenant.cs:86`.
- Truy van khong co dong nao: tra ve `default` do Dapper `QueryFirstOrDefaultAsync` (`DapperSQLDBContext.cs:80-86`).
- Thanh cong: doi tuong `TDto` do Dapper anh xa.
- Loi: khong tra ve gia tri - nem exception.

**Dieu kien xu ly** (theo thu tu thuc thi)
1. `cancellationToken.ThrowIfCancellationRequested()` (`:80`).
2. Neu `scriptSQLQuery` null/rong/trang: `_logger.FailLogic(...)` roi `return default` (`:82-87`).
3. `switch` tren `commandType`: neu `CommandType.Text` thi **chen them tien to** `SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;` vao truoc script (`:89-96`); cac `commandType` khac giu nguyen script.
4. Goi `_pipelineRead.ExecuteAsync(...)` bao boc `_dapperDbContext.Value.GetOne<TDto>(...)` (`:99-109`).
5. Trong `GetOne`, Dapper mo `SqlConnection` moi, thuc thi, dispose (`DapperSQLDBContext.cs:77-86`).

**Side effect** - Ghi log khi guard clause chan (`:84`). Mo/dong mot `SqlConnection` cho moi lan thuc thi. Neu `scriptSQLQuery` chua lenh ghi (INSERT/UPDATE/DELETE), lenh do **se duoc thuc thi** - phuong thuc khong ngan raw SQL ghi du ten la `FindOne...`. Khong mutate tham so dau vao.

**Error handling** - Khong co `try/catch`. `SqlException`, `TimeoutException`, `OperationCanceledException` deu nem ra caller. Polly `_pipelineRead` co the retry (mac dinh 3 lan voi loi transient) va co the nem `BrokenCircuitException` khi circuit breaker mo (`SqlResiliencePolicyFactory.cs:75-162`). Khong co log exception tai lop nay.

**Khi nao NEN dung** - Truy van doc phuc tap (JOIN nhieu bang, CTE, window function) ma LINQ kho dien dat; goi stored procedure tra ve 1 dong (`commandType = CommandType.StoredProcedure`); can hieu nang cao hon EF Core cho truy van doc.

**Khi nao KHONG dung** -
- Khi script duoc ghep tu chuoi nguoi dung nhap: khong co lop chong injection nao, script duoc noi suy truc tiep vao SQL (`:89-96`).
- Khi can doc du lieu chinh xac tuyet doi (khong dirty read): voi `CommandType.Text`, isolation level bi ha xuong `READ UNCOMMITTED`.
- Khi can ghi du lieu co dien cac cot audit tren ban ghi va co publish domain event: dung `CreateAsync`/`UpdateAsync`. Luu y: **khong duong nao trong module sinh audit trail dang ban ghi audit log** (xem muc 3, van de 26).
- Khi can chay trong transaction cua caller: phuong thuc nay luon mo connection rieng.

**Gioi han** - Hardcode `SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;` cho `CommandType.Text`, khong the tat. `commandTimeout` mac dinh 30 giay, khong co gioi han tren. Khong phan biet duoc "khong tim thay" voi "script rong" khi `TDto` la reference type (ca hai deu `null`). `TDto` khong co rang buoc `class`, nen `default` co the la gia tri hop le cua value type gay nham lan. Retry cua Polly ap dung cho ca script co side effect ghi, co the gay thuc thi lai lenh ghi.

---

### 2.3 FindAllWithScriptAsync&lt;TDto&gt;

**Signature**

```csharp
public virtual async Task<IEnumerable<TDto>> FindAllWithScriptAsync<TDto>(
    string scriptSQLQuery,
    DynamicParameters parameters,
    int commandTimeout = 30,
    CommandType commandType = CommandType.Text,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Thuc thi `scriptSQLQuery` qua Dapper `QueryAsync<TDto>` va tra ve toan bo tap ket qua (`CoreSQLTenant.cs:151-161` -> `DapperSQLDBContext.cs:100-123`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `scriptSQLQuery` | `string` | Co | `IsNullOrWhiteSpace` -> log + `return null` (`:134-139`) | Khong co |
| `parameters` | `DynamicParameters` | Khong | Khong validate | Khong co |
| `commandTimeout` | `int` | Khong | Khong validate | `30` |
| `commandType` | `CommandType` | Khong | `Text` thi chen tien to isolation level (`:141-148`) | `CommandType.Text` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`:132`) | `default` |

**Output** - `Task<IEnumerable<TDto>>`.
- Script rong/trang: **`null`** (`:138`) - khac voi `FindOneWithScriptAsync` tra ve `default`, va khac voi cac ham `FindAll...` cua EF Core tra ve `[]`.
- Truy van khong co dong nao: `IEnumerable<TDto>` rong (Dapper `QueryAsync` tra ve collection rong, khong phai `null`).
- Thanh cong: collection cac `TDto`.

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` (`:132`).
2. Guard `IsNullOrWhiteSpace(scriptSQLQuery)` -> log + `return null` (`:134-139`).
3. `switch` `commandType`: `Text` -> them `SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;` (`:141-148`).
4. `_pipelineRead.ExecuteAsync` bao boc `_dapperDbContext.Value.GetAll<TDto>(...)` (`:151-161`).

**Side effect** - Ghi log khi guard chan (`:136`). Mo/dong `SqlConnection`. Script ghi van duoc thuc thi.

**Error handling** - Khong `try/catch`. Exception nem ra caller. Polly `_pipelineRead` retry / circuit breaker nhu 2.2.

**Khi nao NEN dung** - Doc danh sach lon voi truy van SQL toi uu thu cong; goi stored procedure tra ve nhieu dong.

**Khi nao KHONG dung** -
- Khi caller khong xu ly `null`: ham tra ve `null` (khong phai list rong) neu script rong, de gay `NullReferenceException` khi `.Count()`/`foreach`.
- Khi can phan trang server-side: khong co tham so `Skip`/`Take`; toan bo tap ket qua duoc keo ve bo nho.
- Khi script co the do nguoi dung dieu khien (injection).

**Gioi han** - Bat doi xung ve gia tri tra ve (`null` vs `[]`) so voi `FindAllAsync`/`FindAllSortDeletedAsync`. Khong gioi han so dong tra ve. Dirty read hardcode voi `CommandType.Text`. `DapperSQLDBContext.GetAll` cung tra ve `default` (null) neu script rong (`DapperSQLDBContext.cs:108-111`).

---

### 2.4 FindOneWithScalarScriptAsync&lt;TDto&gt;

**Signature**

```csharp
public virtual async Task<TDto> FindOneWithScalarScriptAsync<TDto>(
    string scriptSQLQuery,
    DynamicParameters parameters,
    int commandTimeout = 30,
    CommandType commandType = CommandType.Text,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Thuc thi `scriptSQLQuery` qua Dapper `ExecuteScalarAsync<TDto>` de lay mot gia tri don (COUNT, SUM, MAX, mot cot...) (`CoreSQLTenant.cs:201-212` -> `DapperSQLDBContext.cs:137-162`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `scriptSQLQuery` | `string` | Co | `IsNullOrWhiteSpace` -> log + `return default` (`:184-189`) | Khong co |
| `parameters` | `DynamicParameters` | Khong | Khong validate | Khong co |
| `commandTimeout` | `int` | Khong | Khong validate | `30` |
| `commandType` | `CommandType` | Khong | `Text` -> chen tien to isolation level (`:191-198`) | `CommandType.Text` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`:182`) | `default` |

**Output** - `Task<TDto>`.
- Script rong/trang: `default` cua `TDto` (`:188`).
- Truy van khong tra ve dong nao hoac tra ve `NULL`: `default` cua `TDto` (hanh vi `ExecuteScalarAsync`).
- Thanh cong: gia tri cot dau tien cua dong dau tien, convert sang `TDto`.

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` (`:182`).
2. Guard script rong -> log + `return default` (`:184-189`).
3. `switch` `commandType` chen tien to isolation level cho `Text` (`:191-198`).
4. `_pipelineRead.ExecuteAsync` bao boc `GetOneExecute<TDto>(...)` (`:201-212`).

> [!NOTE]
> Vi tien to `SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;` duoc chen truoc script, `ExecuteScalarAsync` lay **cot dau tien cua dong dau tien cua tap ket qua dau tien**. Voi script `Text` co nhieu cau lenh, ket qua thuc te phu thuoc vao thu tu cau lenh trong script - **khong xac dinh duoc tu source code** la SQL Server luon bo qua statement `SET` khi tinh tap ket qua dau tien; can kiem chung thuc te truoc khi dua vao production.

**Side effect** - Ghi log khi guard chan (`:186`). Mo/dong `SqlConnection`. Script ghi van duoc thuc thi.

**Error handling** - Khong `try/catch`. Exception nem ra caller. Loi convert kieu (`InvalidCastException`) tu Dapper cung nem ra.

**Khi nao NEN dung** - Lay `COUNT(*)`, `SUM`, `MAX`, kiem tra ton tai (`SELECT 1 WHERE EXISTS ...`), hoac lay mot gia tri cau hinh don.

**Khi nao KHONG dung** -
- Khi can nhieu cot hoac nhieu dong: dung 2.2 / 2.3.
- Khi can dem chinh xac trong giao dich: dirty read do `READ UNCOMMITTED`.
- Khi script do nguoi dung dieu khien.

**Gioi han** - Khong co API `CountAsync` bang EF Core, nen day la cach duy nhat trong lop de dem, buoc phai viet raw SQL. `TDto` khong co rang buoc, `default` co the trung voi gia tri nghiep vu hop le (vi du `0`).

---

### 2.5 IsExecuteNonQueryAsync

**Signature**

```csharp
public virtual async Task<bool> IsExecuteNonQueryAsync(
    string scriptSQLQuery,
    DbConnection context,
    DbTransaction transaction,
    DynamicParameters parameters,
    int commandTimeout = 30,
    CommandType commandType = CommandType.Text,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Thuc thi mot lenh SQL khong tra ve tap ket qua (INSERT/UPDATE/DELETE/DDL/stored procedure ghi) truc tiep tren `DbConnection` va `DbTransaction` do caller cung cap, tra ve `true` neu `rowsAffected != 0` (`CoreSQLTenant.cs:245-254`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `scriptSQLQuery` | `string` | Co | `IsNullOrWhiteSpace` -> log + `return false` (`:237-242`) | Khong co |
| `context` | `DbConnection` | Co | **Khong null-check.** `null` gay `NullReferenceException` tai `:245` | Khong co |
| `transaction` | `DbTransaction` | Khong (co the `null`) | Khong validate; truyen vao `CommandDefinition(transaction: ...)` (`:249`) | Khong co |
| `parameters` | `DynamicParameters` | Khong | Khong validate; truyen vao `CommandDefinition` (`:248`) | Khong co |
| `commandTimeout` | `int` | Khong | Khong validate | `30` |
| `commandType` | `CommandType` | Khong | **Khong** co `switch` chen isolation level; truyen nguyen vao `CommandDefinition` (`:251`) | `CommandType.Text` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`:235`) **va** duoc truyen xuong Dapper qua `CommandDefinition(cancellationToken: ...)` (`:252`) | `default` |

**Output** - `Task<bool>`.
- Script rong/trang: `false` (`:241`).
- `rowsAffected == 0` (lenh chay thanh cong nhung khong dong nao bi anh huong): `false` (bieu thuc `affected != 0` tai `:254`).
- `rowsAffected != 0`: `true`. Bao gom `rowsAffected > 0` va **`-1`** - gia tri Dapper tra ve khi proc/batch bat `SET NOCOUNT ON` (code ghi chu tai `:244`: "-1 (SET NOCOUNT ON) van la thuc thi thanh cong"). Truoc day dieu kien la `> 0` nen proc co `SET NOCOUNT ON` bi bao `false` du da chay thanh cong; **van de nay da duoc giai quyet**.
- Loi: khong tra ve gia tri - nem exception.

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` (`:235`).
2. Guard `IsNullOrWhiteSpace(scriptSQLQuery)` -> log + `return false` (`:237-242`).
3. Goi `context.ExecuteAsync(new CommandDefinition(commandText, parameters, transaction, commandTimeout, commandType, cancellationToken))` (Dapper extension) (`:245-252`).
4. `return affected != 0` (`:254`).

**Side effect** - **Ghi du lieu vao DB** (day la muc dich). Tham gia vao `transaction` do caller quan ly. Ghi log khi guard chan (`:239`). **Khong** goi `SaveChangesAsync`, nen **khong dien cac cot audit (`ModifiedUser`, `ModifiedDate`, ...) va khong publish domain event**.

**Error handling** - Khong `try/catch`. `SqlException` nem ra caller. **Co chu dich khong duoc bao boc bang `_pipelineWrite`** (khong retry, khong circuit breaker, khong log resilience): lenh chay trong transaction cua caller nen retry rieng le se sai ngu canh. Day van la ngoai le so voi moi API ghi khac, nhung nay la thiet ke co y, khong phai thieu sot. Voi `cancellationToken` da duoc huy **giua luc lenh dang chay**, huy duoc truyen xuong Dapper/SqlClient; exception cu the nem ra phu thuoc SqlClient (khong xac dinh duoc tu source code) va caller phai tu rollback/xu ly transaction.

**Khi nao NEN dung** - Khi can thuc thi lenh ghi raw SQL trong cung mot transaction do caller mo (vi du bulk delete, update theo dieu kien phuc tap, goi stored procedure ghi, ke ca proc co `SET NOCOUNT ON`).

**Khi nao KHONG dung** -
- Khi khong co san `DbConnection` dang mo: ham khong tu tao connection, `context` `null` gay `NullReferenceException`.
- Khi can dien cot audit / publish domain event: hai co che nay chi chay trong `WriteDbContext.SaveChangesAsync` (`WriteDbContext.cs:75-93`), ham nay bo qua hoan toan. Luu y: **audit trail dang bang audit log khong ton tai o bat ky duong nao** trong module (xem muc 3, van de 26), nen day khong phai diem khac biet giua `IsExecuteNonQueryAsync` va `CreateAsync`/`UpdateAsync`.
- Khi can retry tu dong khi loi transient: khong co Polly (co chu dich).
- Khi can phan biet "proc chay nhung 0 dong" voi "proc chay thanh cong" trong proc co `SET NOCOUNT ON`: ca hai deu cho `-1` -> `true`; bieu thuc `!= 0` khong phan biet duoc.

**Gioi han** -
- Thu tu tham so trong signature (`scriptSQLQuery, context, transaction, parameters, ...`) **khac** thu tu trong XML doc (`scriptSQLQuery, transaction, parameters, context, ...`, `:217-223`) - doc sai, code dung.
- Khong su dung `_dapperDbContext`, tuc khong dung connection string cua lop; hoan toan phu thuoc connection cua caller.
- Khong chong SQL injection.
- Khong co Polly (co chu dich), la ngoai le duy nhat trong lop.
- Lenh DDL (hoac batch co the tra `-1`) cung duoc coi la `true`.

---

### 2.6 FindByIdAsync

**Signature**

```csharp
public virtual async Task<TEntityFrom> FindByIdAsync(
    object id, CancellationToken cancellationToken = default)
```

**Muc dich** - Tim mot ban ghi `TEntityTo` theo khoa chinh bang `DbSet<TEntityTo>.FindAsync`, kiem tra xoa mem, detach khoi `ChangeTracker`, roi anh xa sang `TEntityFrom` (`CoreSQLTenant.cs:265-300`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `id` | `object` | Co | `id == null` -> log + `return null` (`:270-275`). Khong kiem tra kieu; phai khop kieu khoa chinh cua `TEntityTo` | Khong co |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`:268`); token ben trong pipeline (`ct`) duoc truyen vao `CreateDbContextAsync` va `FindAsync` (`:281, 284`) | `default` |

**Output** - `Task<TEntityFrom>`.
- `id` la `null`: `null` (`:274`).
- Khong tim thay ban ghi: `null` (`:286-289`).
- **Ban ghi da xoa mem** (`TEntityTo` co cot `IsDeleted` va gia tri `true`): `null` (`:291, 295`). Neu `TEntityTo` **khong co** cot `IsDeleted` thi bo qua buoc nay, khong loi.
- Tim thay va khong bi xoa mem: doi tuong `TEntityFrom` **moi** tao boi `ProjectTo` (reflection, copy theo ten thuoc tinh trung khop va ghi duoc - `ProjectToExtensions.cs:27-63`) (`:299`).

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` (`:268`).
2. Guard `id == null` -> log + `return null` (`:270-275`).
3. `_pipelineRead.ExecuteAsync`: tao `DBContextRead` (`:280-281`), goi `Set<TEntityTo>().FindAsync(keyValues: [id], ...)` (`:283-284`).
4. Neu entity la `null`: `return null` (`:286-289`).
5. `isSoftDeleted = CoreSQLWriteHelper.IsSoftDeleted(createDbContext, entity)` (`:291`): tra `true` khi metadata EF cua `TEntityTo` co thuoc tinh ten chinh xac `IsDeleted` **va** gia tri hien tai `is true` (`CoreSQLWriteHelper.cs:65-71`). Cot `IsDeleted` kieu nullable co gia tri `null` khong bi coi la xoa mem.
6. `createDbContext.Entry(entity).State = EntityState.Detached` (`:293`).
7. `return isSoftDeleted ? null : entity` (`:295`). Context duoc dispose khi thoat `await using`.
8. `result?.ProjectTo<TEntityTo, TEntityFrom>()` (`:299`).

**Side effect** - Ghi log khi `id` null (`:272`). Tao va dispose mot `DBContextRead` moi. Khong ghi DB. Khong mutate tham so.

**Error handling** - Khong `try/catch`. `InvalidOperationException` (sai so luong/kieu khoa chinh) nem ra caller. `ProjectTo` co `try/catch` **ben trong** cho tung thuoc tinh, chi ghi log ra Console qua `CommonBaseConstant.ConfigLoggerExceptionByConsole` va **bo qua thuoc tinh loi** (`ProjectToExtensions.cs:56-59`) - nghia la mapping co the that bai am tham tung field ma khong nem loi.

**Khi nao NEN dung** - Doc mot ban ghi **con hieu luc** theo khoa chinh don.

**Khi nao KHONG dung** -
- Khi bang co khoa chinh phuc hop: chi truyen duoc mot gia tri (`keyValues: [id]`, `:284`).
- Khi **can lay ban ghi da xoa mem** (doi soat, khoi phuc): ham nay tra `null` cho ban ghi xoa mem, khong co cach de lay chung. Dung `FindOneAsync` (khong loc `IsDeleted`) hoac `FindOneSortDeletedAsync(isDeleted: true)`.
- Khi can phan biet "khong ton tai" voi "da xoa mem": ca hai deu tra `null`.
- Khi can du lieu vua ghi trong cung transaction: ham doc tu `DBContextRead` (co the la replica), khong thay du lieu chua commit cua `DBContextWrite`.

**Gioi han** - Chi ho tro khoa chinh don. `id` la `object` nen sai kieu chi phat hien tai runtime. `FindAsync` uu tien tim trong `ChangeTracker` truoc, nhung vi context vua duoc tao moi nen thuc te luon di DB. Mapping bang reflection cham hon mapping tinh, va bo qua am tham cac thuoc tinh khong khop ten/kieu. Ten cot soft delete hardcode `"IsDeleted"` (`CoreSQLWriteHelper.cs:15`), phai khop **chinh xac** (phan biet hoa thuong, vi `FindProperty`). Hanh vi thay doi so voi ban truoc (truoc day khong loc `IsDeleted`): caller nao tung dua vao viec `FindByIdAsync` tra ban ghi xoa mem se nhan `null`. Khong co tham so `selector`/`sorting`.

---

### 2.7 FindOneSortDeletedAsync&lt;TDto&gt;

**Signature**

```csharp
public virtual async Task<TDto> FindOneSortDeletedAsync<TDto>(
    Expression<Func<TEntityFrom, bool>>[] filters,
    bool isDeleted = false,
    Expression<Func<TEntityFrom, TDto>> selector = null,
    Func<SortBuilder<TEntityFrom>, SortBuilder<TEntityFrom>> sorting = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Tim ban ghi dau tien (sau khi sap xep neu co `sorting`) trong `Set<TEntityTo>()` thoa dieu kien `IsDeleted == isDeleted` cong cac `filters`, roi chieu sang `TDto` (bang `selector` xuong SQL, hoac `ProjectTo` trong bo nho) (`CoreSQLTenant.cs:313-352`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `filters` | `Expression<Func<TEntityFrom, bool>>[]` | Khong | `filters is not null && filters.Length > 0` moi ap dung (`:332-338`). `null` hoac rong -> chi loc theo `IsDeleted` | Khong co (phai truyen, co the `null`) |
| `isDeleted` | `bool` | Khong | Khong validate. **`TEntityTo` bat buoc phai co thuoc tinh `IsDeleted` kieu `bool`**, neu khong `EF.Property<bool>(x, "IsDeleted")` (`:330`) se loi khi dich truy van | `false` |
| `selector` | `Expression<Func<TEntityFrom, TDto>>` | Khong | `null` -> lay ca `TEntityTo` roi `ProjectTo<TEntityTo, TDto>` trong bo nho (`:347-349`). Khac `null` -> `TranslateSelector(selector)` dich sang `Expression<Func<TEntityTo, TDto>>` theo **ten thuoc tinh** roi `Select` xuong SQL, chi lay cac cot can dung (`:342-345`). **Khong ho tro lambda long nhau** ben trong selector; moi thuoc tinh dung trong selector phai co **cung ten** o `TEntityTo` (xem muc 3, van de 36) | `null` |
| `sorting` | `Func<SortBuilder<TEntityFrom>, SortBuilder<TEntityFrom>>` | Khong | `null`/khong co tieu chi hop le -> khong sap xep. Xem "Sorting" ben duoi | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`:320`) | `default` |

**Sorting (ap dung chung cho 2.7 - 2.14)** - `sorting` la delegate nhan `SortBuilder<TEntityFrom>` moi va tra ve builder da them tieu chi, vi du `s => s.Desc(x => x.CreatedDate).Asc(x => x.Id)`, hoac voi du lieu tu client `s => s.Parse("createdDate desc, id")` / `s => s.Parse("-createdDate,id")` / `s => s.By("createdDate", descending: true)` (`SortOption.cs:156-207`). Cach hoat dong, doi chieu `SortOption.cs`:
- `SortBuilder<TEntityFrom>.Resolve(sorting)` (`SortOption.cs:201-206`): delegate `null` hoac khong them tieu chi nao -> `null` (khong sap xep).
- `Asc`/`Desc` nhan `Expression<Func<T, object>>` chi dang `x => x.Property`; ten thuoc tinh duoc lay tu lambda (`SortOption.cs:36-49`), lambda dang khac (long nhau, goi ham) nem `ArgumentException("Chi ho tro lambda dang x => x.Property.")`. `By` va `Parse` nhan ten dang chuoi.
- `Parse(string)` (`SortOption.cs:57-86`): tach theo dau phay; tien to `-` -> giam dan (dau `+`/`-` dau bi cat); token thu hai `desc` (khong phan biet hoa thuong) -> giam dan; cac gia tri khac cua token thu hai (ke ca `asc`) -> tang dan; chuoi null/rong/trang -> khong them tieu chi.
- `ApplySorting(sorting, createDbContext.Model.FindEntityType(typeof(TEntityTo)))` (`SortOption.cs:98-144`): ten duoc **trim** va so khop **khong phan biet hoa thuong** voi `entityType.GetProperties()` cua **`TEntityTo`** (khong phai `TEntityFrom`); ten khong khop -> **bo qua am tham**, khong log, khong loi. Tieu chi hop le dau tien -> `OrderBy`/`OrderByDescending`, cac tieu chi sau -> `ThenBy`/`ThenByDescending`. Dich xuong SQL bang `EF.Property<T>(x, ten)`. Neu `entityType` la `null` (kieu khong co trong model) hoac khong co tieu chi hop le -> giu nguyen query.
- Sorting chay **truoc** `FirstOrDefault`/`ToList`/`Select`, nen voi ham `FindOne*` no quyet dinh "ban ghi dau tien" la ban ghi nao.

**Output** - `Task<TDto>`.
- Khong tim thay: `default` cua `TDto` (nhanh selector: `FirstOrDefaultAsync` tra `default`, `:344`; nhanh `ProjectTo`: `:349`).
- Tim thay, `selector` khac `null`: `TDto` do EF dung tu projection (`:344`).
- Tim thay, `selector = null`: doi tuong `TDto` moi tao boi `ProjectTo` (`:349`).

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` (`:320`).
2. `_pipelineRead.ExecuteAsync`: tao `DBContextRead` (`:325-326`).
3. `query = createDbContext.Set<TEntityTo>()` (`:328`).
4. `query = query.Where(x => EF.Property<bool>(x, IsDeleted) == isDeleted)` - **luon ap dung, khong dieu kien** (`:330`).
5. Neu `filters` khac `null` va co phan tu: `filters.ReplaceParameters<TEntityFrom, TEntityTo>()` dich tham so lambda sang `TEntityTo` (`:334-335`), roi `Aggregate` ghep bang `Where` lien tiep (AND) (`:337`).
6. **Sorting**: `query.ApplySorting(SortBuilder<TEntityFrom>.Resolve(sorting), ...)` (`:340`).
7. **Selector**: neu `selector is not null` -> `query.AsNoTracking().Select(TranslateSelector(selector)).FirstOrDefaultAsync(ct)` (`:342-345`) roi ket thuc.
8. Nguoc lai: `query.AsNoTracking().FirstOrDefaultAsync(ct)` (`:347`) roi `result is null ? default : result.ProjectTo<TEntityTo, TDto>()` (`:349`).

**Side effect** - Tao va dispose mot `DBContextRead`. Khong ghi DB, khong ghi log, khong mutate tham so. Delegate `sorting` duoc goi ben trong callback cua Polly nen **co the duoc goi lai** neu pipeline retry.

**Error handling** - Khong `try/catch`. `InvalidOperationException` neu `TEntityTo` khong co thuoc tinh `IsDeleted`. `ArgumentException` tu `WhereReplacerVisitor` neu `TEntityTo` khong co thuoc tinh cung ten voi thuoc tinh duoc dung trong `filters` **hoac `selector`** (`ProjectToExtensions.cs:419-422` dung `Expression.PropertyOrField`). Voi nhanh `selector = null`: `MissingMethodException` neu `TDto` khong co constructor cong khai khong tham so (`Activator.CreateInstance(typeof(TDto))` nam **ngoai** khoi `try/catch` cua `ProjectTo`, `ProjectToExtensions.cs:29`). Voi nhanh `selector`: khong goi `ProjectTo` nen **khong** am tham bo qua thuoc tinh loi - loi anh xa se the hien thanh exception khi dich/chay truy van. `ArgumentException` neu `sorting` dung `Asc`/`Desc` voi lambda khong phai `x => x.Property`. Polly `_pipelineRead` co the retry / nem `BrokenCircuitException`.

**Khi nao NEN dung** - Lay mot ban ghi theo dieu kien nghiep vu, co phan biet ban ghi da xoa mem, va can DTO chieu ra ngoai; can chon "ban ghi dau tien" theo thu tu xac dinh (vi du ban ghi moi nhat theo `CreatedDate`); chi can vai cot (dung `selector` de khong keo ca hang).

**Khi nao KHONG dung** -
- Khi `TEntityTo` khong co cot `IsDeleted`: ham se loi. Dung `FindOneAsync<TDto>` thay the.
- Khi `selector` can lambda long nhau (vi du `x => new Dto { Items = x.Items.Select(i => i.Id) }`): `WhereReplacerVisitor.VisitLambda` thay tham so cua **moi** lambda bang cung mot tham so `TEntityTo` nen lambda long nhau bi pha. Dung `selector = null` (lay entity roi `ProjectTo`) hoac tu viet truy van.
- Khi ten thuoc tinh trong `selector`/`filters`/`sorting` khong ton tai o `TEntityTo`: `selector`/`filters` nem `ArgumentException`, con `sorting` **bo qua am tham** (ket qua khong duoc sap xep nhu ky vong).
- Khi bieu thuc `filters`/`selector` dung phuong thuc/thuoc tinh khong co ben `TEntityTo`: `ReplaceParameters` chi thay tham so theo **ten** thanh vien, khong ho tro doi ten cot.

**Gioi han** - Ten cot soft delete hardcode la chuoi `"IsDeleted"` (`:26`), khong cau hinh duoc. Co `sorting` nhung khong co phan trang (`Skip`/`Take`). `filters` duoc ghep bang AND, khong ho tro OR o cap API nay. `WhereReplacerVisitor.VisitMember` **chi thay tham so khi truy cap thanh vien truc tiep tren tham so lambda** (`node.Expression is ParameterExpression`, `ProjectToExtensions.cs:419`); lop visitor **khong override `VisitParameter`**, nen cac cho dung tham so truc tiep khong qua thanh vien (vi du `x => Foo(x)`, `x => x`) khong duoc thay va **chua kiem chung duoc hanh vi chinh xac tu source code**; bieu thuc truy cap long nhau kieu `x => x.Child.Code == "A"` thi `x.Child` duoc thay, nhung khi do `TEntityTo` phai co thuoc tinh `Child` cung ten - can test truoc khi dung. `sorting` chi sap xep theo thuoc tinh scalar duoc map trong EF cua `TEntityTo`.

---

### 2.8 FindOneSortDeletedAsync

**Signature**

```csharp
public virtual async Task<TEntityFrom> FindOneSortDeletedAsync(
    Expression<Func<TEntityFrom, bool>>[] filters,
    bool isDeleted = false,
    Func<SortBuilder<TEntityFrom>, SortBuilder<TEntityFrom>> sorting = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Giong 2.7 nhung tra ve `TEntityFrom` thay vi `TDto`, **khong co `selector`** (`CoreSQLTenant.cs:363-397`).

**Input hop le** - Giong bang o 2.7 tru `selector`: `filters` kiem tra tai `:382-388`, `isDeleted` dung tai `:380`, `sorting` ap tai `:390` (quy tac "Sorting" o 2.7), `cancellationToken` tai `:369`.

**Output** - `Task<TEntityFrom>`.
- Khong tim thay: `null` (`result?.ProjectTo<...>()` tai `:396`).
- Tim thay: doi tuong `TEntityFrom` moi tao boi `ProjectTo`.

> [!NOTE]
> Khac biet hanh vi so voi 2.7: overload `TDto` dung `result is null ? default : ...` (`:349`) con overload nay dung toan tu `?.` (`:396`). Voi `TEntityFrom : class` ket qua tuong duong (`null`), nhung voi `TDto` la value type thi 2.7 tra ve `default(TDto)` chu khong phai `null`.

**Dieu kien xu ly** - Giong 2.7, buoc 1-6 (`:369-390`), buoc cuoi la `query.AsNoTracking().FirstOrDefaultAsync(ct)` (`:392`) roi `result?.ProjectTo<TEntityTo, TEntityFrom>()` (`:396`).

**Side effect** - Tao va dispose mot `DBContextRead`. Khong ghi DB, khong ghi log.

**Error handling** - Giong 2.7 (tru phan `selector`). Khong `try/catch`.

**Khi nao NEN dung** - Khi tang goi can chinh kieu domain `TEntityFrom` (khong can DTO rieng), co phan biet soft delete, va co the can sap xep truoc khi lay ban ghi dau tien.

**Khi nao KHONG dung** - Giong 2.7. Ngoai ra khong dung khi can chi lay mot vai cot: overload nay **khong co `selector`**, `ProjectTo` luon `SELECT` toan bo cot cua `TEntityTo` roi moi map trong bo nho. Dung 2.7 voi `selector`.

**Gioi han** - Giong 2.7. Doi tuong tra ve la ban sao detached (`AsNoTracking`, `:392`), sua doi no khong tu dong duoc luu; phai goi `UpdateAsync`.

---

### 2.9 FindOneAsync&lt;TDto&gt;

**Signature**

```csharp
public virtual async Task<TDto> FindOneAsync<TDto>(
    Expression<Func<TEntityFrom, bool>>[] filters,
    Expression<Func<TEntityFrom, TDto>> selector = null,
    Func<SortBuilder<TEntityFrom>, SortBuilder<TEntityFrom>> sorting = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Tim ban ghi dau tien (sau sap xep neu co) thoa `filters`, **khong** ap dung dieu kien `IsDeleted`, roi chieu sang `TDto` (`CoreSQLTenant.cs:409-445`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `filters` | `Expression<Func<TEntityFrom, bool>>[]` | Khong | `filters is not null && filters.Length > 0` (`:425-431`). `null`/rong -> **khong co dieu kien nao**, lay ban ghi dau tien cua bang | Khong co |
| `selector` | `Expression<Func<TEntityFrom, TDto>>` | Khong | Nhu 2.7: khac `null` -> dich + `Select` xuong SQL (`:435-438`); `null` -> `ProjectTo` trong bo nho (`:440-442`) | `null` |
| `sorting` | `Func<SortBuilder<TEntityFrom>, SortBuilder<TEntityFrom>>` | Khong | Nhu 2.7 (quy tac "Sorting") | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`:415`) | `default` |

**Output** - `Task<TDto>`. Khong tim thay: `default` cua `TDto`. Tim thay: `TDto` do projection (selector) hoac moi tao boi `ProjectTo` (`:437, 442`).

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` (`:415`).
2. Tao `DBContextRead` trong `_pipelineRead.ExecuteAsync` (`:420-421`).
3. `query = createDbContext.Set<TEntityTo>()` (`:423`) - **khong co `Where` cho `IsDeleted`**.
4. Neu `filters` co phan tu: `ReplaceParameters` + `Aggregate` `Where` (`:425-431`).
5. Sorting: `ApplySorting(...)` (`:433`).
6. Neu `selector` khac `null`: `AsNoTracking().Select(TranslateSelector(selector)).FirstOrDefaultAsync(ct)` (`:435-438`).
7. Nguoc lai: `AsNoTracking().FirstOrDefaultAsync(ct)` (`:440`) roi `result is null ? default : result.ProjectTo<TEntityTo, TDto>()` (`:442`).

**Side effect** - Tao va dispose `DBContextRead`. Khong ghi DB, khong ghi log (khong co guard clause nao ghi log trong ham nay).

**Error handling** - Khong `try/catch`. `ArgumentException` tu `WhereReplacerVisitor` neu ten thanh vien trong `filters`/`selector` khong ton tai o `TEntityTo`. `ArgumentException` neu `sorting` dung lambda khong dang `x => x.Property`. Polly retry / `BrokenCircuitException`.

**Khi nao NEN dung** - Khi bang **khong co** cot `IsDeleted`, hoac khi co chu dich lay ca ban ghi da xoa mem (vi du doi soat, audit); khi can lay mot ban ghi theo thu tu xac dinh (`sorting`) hoac chi vai cot (`selector`).

**Khi nao KHONG dung** -
- Khi nghiep vu can loai ban ghi da xoa mem: ham nay **khong** loc; phai dung `FindOneSortDeletedAsync`. Day la nguyen nhan loi logic rat de xay ra vi ten ham gan giong nhau.
- Khi truyen `filters = null`: se lay ban ghi bat ky (hoac ban ghi dau tien theo `sorting`) trong bang ma khong bao loi.
- Khi `selector` can lambda long nhau (xem 2.7).
- Khi can sap xep theo thuoc tinh khong co o `TEntityTo`: tieu chi bi bo qua am tham.

**Gioi han** - Khong guard `filters` null (chi bo qua), nen goi sai khong duoc canh bao. Khong phan trang. Mapping reflection (nhanh `selector = null`). Truyen `cancellationToken` theo **vi tri** thu 2 se khong con bien dich duoc (tham so thu 2 gio la `selector`) - phai dung ten `cancellationToken:` (xem muc 3, van de 35).

---

### 2.10 FindOneAsync

**Signature**

```csharp
public virtual async Task<TEntityFrom> FindOneAsync(
    Expression<Func<TEntityFrom, bool>>[] filters,
    Func<SortBuilder<TEntityFrom>, SortBuilder<TEntityFrom>> sorting = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Giong 2.9 nhung tra ve `TEntityFrom`, khong co `selector` (`CoreSQLTenant.cs:455-486`).

**Input hop le** - Giong 2.9 tru `selector` (`filters` tai `:471-477`, `sorting` tai `:479`, `cancellationToken` tai `:460`).

**Output** - `Task<TEntityFrom>`. Khong tim thay: `null` (`result?.ProjectTo<...>()`, `:485`). Tim thay: `TEntityFrom` moi.

**Dieu kien xu ly** - Giong 2.9: `ThrowIfCancellationRequested` (`:460`) -> `Set<TEntityTo>()` khong loc `IsDeleted` (`:469`) -> ap `filters` neu co (`:471-477`) -> sorting (`:479`) -> `AsNoTracking().FirstOrDefaultAsync` (`:481`) -> `result?.ProjectTo<TEntityTo, TEntityFrom>()` (`:485`).

**Side effect** - Tao va dispose `DBContextRead`. Khong ghi DB, khong ghi log.

**Error handling** - Khong `try/catch`. Giong 2.9.

**Khi nao NEN dung** - Bang khong co cot `IsDeleted`, hoac can lay ca ban ghi da xoa mem, va tang goi dung truc tiep kieu `TEntityFrom`; co the sap xep de chon ban ghi dau tien.

**Khi nao KHONG dung** - Giong 2.9. Khong dung khi ky vong hanh vi "chi lay ban ghi con hieu luc". Khong dung khi chi can vai cot (khong co `selector`).

**Gioi han** - Giong 2.9.

---

### 2.11 FindAllSortDeletedAsync&lt;TDto&gt;

**Signature**

```csharp
public virtual async Task<List<TDto>> FindAllSortDeletedAsync<TDto>(
    Expression<Func<TEntityFrom, bool>>[] filters,
    bool isDeleted = false,
    Expression<Func<TEntityFrom, TDto>> selector = null,
    Func<SortBuilder<TEntityFrom>, SortBuilder<TEntityFrom>> sorting = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Lay toan bo ban ghi thoa `IsDeleted == isDeleted` va `filters`, co the sap xep, chieu sang `List<TDto>` (`CoreSQLTenant.cs:499-538`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `filters` | `Expression<Func<TEntityFrom, bool>>[]` | Khong | `filters is not null && filters.Length > 0` (`:518-524`) | Khong co |
| `isDeleted` | `bool` | Khong | `TEntityTo` phai co thuoc tinh `IsDeleted` kieu `bool` (`:516`) | `false` |
| `selector` | `Expression<Func<TEntityFrom, TDto>>` | Khong | Nhu 2.7: khac `null` -> `Select` xuong SQL (`:528-531`); `null` -> `ProjectTo` trong bo nho (`:533-535`) | `null` |
| `sorting` | `Func<SortBuilder<TEntityFrom>, SortBuilder<TEntityFrom>>` | Khong | Nhu 2.7 (quy tac "Sorting") | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`:506`) | `default` |

**Output** - `Task<List<TDto>>`.
- Khong co ban ghi nao: list rong, khong phai `null`. Nhanh `selector = null`: `[]` (`:535`); nhanh `selector`: `ToListAsync` tra list rong (`:530`).
- Co ban ghi: `List<TDto>` do projection (selector) hoac do `ProjectTo` (overload `List<TEntity>`, `ProjectToExtensions.cs:76-126`) (`:535`).
- XML doc cua cac ham `FindAll*` hien da ghi dung "danh sach rong" (`:497, 547, 593, 639`) - mau thuan truoc day (doc ghi "null") **da duoc sua** (xem muc 3, van de 2).

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` (`:506`).
2. Tao `DBContextRead` (`:511-512`).
3. `query = Set<TEntityTo>()` (`:514`).
4. `query.Where(x => EF.Property<bool>(x, IsDeleted) == isDeleted)` - luon ap dung (`:516`).
5. Ap `filters` neu co, ghep AND (`:518-524`).
6. Sorting: `ApplySorting(...)` (`:526`).
7. Neu `selector` khac `null`: `AsNoTracking().Select(TranslateSelector(selector)).ToListAsync(ct)` (`:528-531`).
8. Nguoc lai: `AsNoTracking().ToListAsync(ct)` (`:533`) roi `result.IsNullOrEmpty() ? [] : result.ProjectTo<TEntityTo, TDto>()` (`:535`).

**Side effect** - Tao va dispose `DBContextRead`. Khong ghi DB, khong ghi log.

**Error handling** - Khong `try/catch`. `InvalidOperationException` neu thieu cot `IsDeleted`. `ArgumentException` tu `WhereReplacerVisitor` neu ten thanh vien trong `filters`/`selector` khong co o `TEntityTo`. Nhanh `selector = null`: `ProjectTo` bat exception cho **tung entity** va **tung thuoc tinh**, ghi log Console va bo qua (`ProjectToExtensions.cs:110-123`) - entity loi hoan toan se bi loai khoi ket qua ma khong nem loi, khien so luong phan tu tra ve co the **it hon** so ban ghi trong DB. Nhanh `selector` khong co hanh vi am tham nay.

**Khi nao NEN dung** - Lay danh sach ban ghi con hieu luc theo dieu kien, tra ra DTO cho API; can thu tu xac dinh (`sorting`), hoac sap xep theo du lieu client (`s => s.Parse(sortString)`); chi can vai cot (`selector`).

**Khi nao KHONG dung** -
- Khi bang co nhieu du lieu: **khong co phan trang**, `ToListAsync` keo toan bo ket qua ve bo nho.
- Khi `TEntityTo` khong co cot `IsDeleted`.
- Khi `selector` can lambda long nhau (xem 2.7).
- Khi can tin chac thu tu theo ten thuoc tinh client gui len: ten khong hop le bi bo qua am tham, ket qua co the khong duoc sap xep.

**Gioi han** - Khong `Skip`/`Take`, khong gioi han so dong -> rui ro OOM va timeout voi bang lon (da co `sorting` nhung chua co phan trang). Nhanh `selector = null`: `ProjectTo` chay reflection cho tung thuoc tinh cua tung phan tu -> chi phi CPU tuyen tinh theo `so ban ghi x so thuoc tinh`. Ten cot soft delete hardcode `"IsDeleted"`. Chu y thu tu tham so moi (xem muc 3, van de 35).

---

### 2.12 FindAllSortDeletedAsync

**Signature**

```csharp
public virtual async Task<List<TEntityFrom>> FindAllSortDeletedAsync(
    Expression<Func<TEntityFrom, bool>>[] filters,
    bool isDeleted = false,
    Func<SortBuilder<TEntityFrom>, SortBuilder<TEntityFrom>> sorting = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Giong 2.11 nhung tra ve `List<TEntityFrom>`, khong co `selector` (`CoreSQLTenant.cs:549-583`).

**Input hop le** - Giong 2.11 tru `selector` (`filters` tai `:568-574`, `isDeleted` tai `:566`, `sorting` tai `:576`, `cancellationToken` tai `:555`).

**Output** - `Task<List<TEntityFrom>>`. Khong co ban ghi: `[]` (`:582`). Co ban ghi: `List<TEntityFrom>`. XML doc tai `:547` hien ghi dung "danh sach rong".

**Dieu kien xu ly** - Giong 2.11: `ThrowIfCancellationRequested` (`:555`) -> `Set<TEntityTo>()` (`:564`) -> `Where` `IsDeleted` (`:566`) -> `filters` (`:568-574`) -> sorting (`:576`) -> `AsNoTracking().ToListAsync` (`:578`) -> `result.IsNullOrEmpty() ? [] : result.ProjectTo<TEntityTo, TEntityFrom>()` (`:582`).

**Side effect** - Tao va dispose `DBContextRead`. Khong ghi DB, khong ghi log.

**Error handling** - Khong `try/catch`. Giong 2.11.

**Khi nao NEN dung** - Lay danh sach entity domain con hieu luc de xu ly nghiep vu trong process, co sap xep.

**Khi nao KHONG dung** - Giong 2.11. Khong dung khi chi can vai cot (khong co `selector`).

**Gioi han** - Giong 2.11.

---

### 2.13 FindAllAsync&lt;TDto&gt;

**Signature**

```csharp
public virtual async Task<List<TDto>> FindAllAsync<TDto>(
    Expression<Func<TEntityFrom, bool>>[] filters,
    Expression<Func<TEntityFrom, TDto>> selector = null,
    Func<SortBuilder<TEntityFrom>, SortBuilder<TEntityFrom>> sorting = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Lay toan bo ban ghi thoa `filters`, **khong** loc `IsDeleted`, co the sap xep, chieu sang `List<TDto>` (`CoreSQLTenant.cs:595-631`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `filters` | `Expression<Func<TEntityFrom, bool>>[]` | Khong | `filters is not null && filters.Length > 0` (`:611-617`). `null`/rong -> **lay toan bo bang** | Khong co |
| `selector` | `Expression<Func<TEntityFrom, TDto>>` | Khong | Nhu 2.7: khac `null` -> `Select` xuong SQL (`:621-624`); `null` -> `ProjectTo` (`:626-628`) | `null` |
| `sorting` | `Func<SortBuilder<TEntityFrom>, SortBuilder<TEntityFrom>>` | Khong | Nhu 2.7 (quy tac "Sorting") | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`:601`) | `default` |

**Output** - `Task<List<TDto>>`. Khong co ban ghi: list rong (`[]` tai `:628`, hoac list rong tu `ToListAsync` tai `:623`). Co ban ghi: `List<TDto>`. XML doc tai `:593` hien ghi dung "danh sach rong".

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` (`:601`).
2. Tao `DBContextRead` (`:606-607`).
3. `query = Set<TEntityTo>()` (`:609`) - **khong co `Where` `IsDeleted`**.
4. Ap `filters` neu co (`:611-617`).
5. Sorting (`:619`).
6. Neu `selector` khac `null`: `AsNoTracking().Select(TranslateSelector(selector)).ToListAsync(ct)` (`:621-624`).
7. Nguoc lai: `AsNoTracking().ToListAsync(ct)` (`:626`) roi `result.IsNullOrEmpty() ? [] : result.ProjectTo<TEntityTo, TDto>()` (`:628`).

**Side effect** - Tao va dispose `DBContextRead`. Khong ghi DB, khong ghi log.

**Error handling** - Khong `try/catch`. Giong 2.11.

**Khi nao NEN dung** - Bang khong co cot `IsDeleted`; hoac can lay ca ban ghi da xoa mem (bao cao, doi soat); can sap xep va/hoac chi lay vai cot.

**Khi nao KHONG dung** -
- Khi nghiep vu can loai ban ghi da xoa mem.
- Khi `filters` co the la `null`/rong ma khong co chu dich: se `SELECT` toan bang.
- Khi bang lon: khong phan trang.
- Khi `selector` can lambda long nhau (xem 2.7).

**Gioi han** - Truong hop `filters = null` va bang lon la truong hop nguy hiem nhat: khong guard, khong log, khong gioi han so dong (`sorting` khong giam rui ro nay). Truyen `cancellationToken` theo vi tri thu 2 khong con bien dich duoc (xem muc 3, van de 35).

---

### 2.14 FindAllAsync

**Signature**

```csharp
public virtual async Task<List<TEntityFrom>> FindAllAsync(
    Expression<Func<TEntityFrom, bool>>[] filters,
    Func<SortBuilder<TEntityFrom>, SortBuilder<TEntityFrom>> sorting = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Giong 2.13 nhung tra ve `List<TEntityFrom>`, khong co `selector` (`CoreSQLTenant.cs:641-672`).

**Input hop le** - Giong 2.13 tru `selector` (`filters` tai `:657-663`, `sorting` tai `:665`, `cancellationToken` tai `:646`).

**Output** - `Task<List<TEntityFrom>>`. Khong co ban ghi: `[]` (`:671`). XML doc tai `:639` hien ghi dung "danh sach rong".

**Dieu kien xu ly** - Giong 2.13: `ThrowIfCancellationRequested` (`:646`) -> `Set<TEntityTo>()` khong loc `IsDeleted` (`:655`) -> `filters` (`:657-663`) -> sorting (`:665`) -> `AsNoTracking().ToListAsync` (`:667`) -> `result.IsNullOrEmpty() ? [] : result.ProjectTo<TEntityTo, TEntityFrom>()` (`:671`).

**Side effect** - Tao va dispose `DBContextRead`. Khong ghi DB, khong ghi log.

**Error handling** - Khong `try/catch`. Giong 2.13.

**Khi nao NEN dung** - Giong 2.13, khi tang goi dung truc tiep `TEntityFrom`.

**Khi nao KHONG dung** - Giong 2.13. Khong dung khi chi can vai cot (khong co `selector`).

**Gioi han** - Giong 2.13.

---

### 2.15 CreateAsync (TEntityFrom, AuditModel, CancellationToken)

**Signature**

```csharp
public virtual async Task<int> CreateAsync(
    TEntityFrom entity,
    AuditModel auditLog = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Anh xa `entity` tu `TEntityFrom` sang `TEntityTo`, chuyen tiep domain event, `AddAsync` vao `DBContextWrite` moi tao, roi `CoreSQLWriteHelper.SaveAsync(...)` (goi `SaveChangesAsync(audit)` trong Polly write pipeline); tra ve so ban ghi bi anh huong (`CoreSQLTenant.cs:682-728`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `entity` | `TEntityFrom` | Co | `entity is null` -> log + `return 0` (`:689-694`) | Khong co |
| `auditLog` | `AuditModel` | Khong | Khong validate. `null` -> `OnBeforeSaveChanges` van chay va van dien `CreatedUser/CreatedUserCode/CreatedUserOrganization` bang gia tri mac dinh `Anonymous`/`AnonymousCode`/`OrganizationForISC` cho entity `Added` (`WriteDbContext.cs:139-159`); `DetectChangesAudit` thoat som (`WriteDbContext.cs:194-197`) nhung dieu do khong doi ket qua vi ham nay luon `return []` | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`:687`) | `default` |

**Output** - `Task<int>`.
- `entity` la `null`: `0` (`:693`).
- `entityConvert` la `null`: `0` (`:706`) - xem "Gioi han".
- Thanh cong: so ban ghi bi anh huong do `SaveChangesAsync` tra ve (thuong `1`, co the > 1 neu co cascade/owned entity).
- `SaveChangesAsync` tra ve `0`: `0`.
- `DbUpdateConcurrencyException`: **`0`** (duoc `CoreSQLWriteHelper.SaveAsync` bat va ghi log, khong nem ra) (`CoreSQLWriteHelper.cs:106-111`).
- Loi khac: nem exception, khong tra ve gia tri.

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` (`:687`).
2. Guard `entity is null` -> log + `return 0` (`:689-694`).
3. Lay `domainEvents`: neu `entity is IAggregate` thi `entityWithDomainEventsFrom.DomainEvents`, nguoc lai `[]` (`:696-697`).
4. `entityConvert = ProjectToExtensions.MapUsingExpression<TEntityFrom, TEntityTo>(entity)` (`:699-700`).
5. Guard `entityConvert is null` -> log + `return 0` (`:702-707`).
6. Neu `entityConvert is IAggregate`: `DomainEvents.AddRange(domainEvents)` (`:710-713`).
7. Tao `DBContextWrite` moi qua factory (`:715-716`).
8. `createDbContext.Set<TEntityTo>().AddAsync(entityConvert, cancellationToken)` (`:720-721`).
9. `CoreSQLWriteHelper.SaveAsync(createDbContext, _pipelineWrite, _logger, auditLog, cancellationToken)` (`:723-725`): vi `createDbContext` moi tao, `Database.CurrentTransaction` la `null` nen di qua `_pipelineWrite.ExecuteAsync(... SaveChangesAsync(audit: auditLog, ct) ...)` (`CoreSQLWriteHelper.cs:100-104`); `DbUpdateConcurrencyException` bi bat va tra `0` (`:106-111`).
10. `return result` (`:727`).

**Side effect** - **Ghi DB (INSERT)**. Ghi log khi guard chan (`:691`, `:704`) va khi xung dot concurrency (`CoreSQLWriteHelper.cs:108`). Tao va dispose `DBContextWrite`. `WriteDbContext.SaveChangesAsync` con:
- Goi `OnBeforeSaveChanges(audit)` (`WriteDbContext.cs:77`) - voi entity `Added` implement `IBaseEntitySQL` thi **cuong che `IsDeleted = false`** (`:154`), dien `CreatedDate/CreatedUser/CreatedUserCode/CreatedUserOrganization` neu dang `null` (`:156-159`), va **cuong che `ModifiedDate/ModifiedUser/ModifiedUserCode/ModifiedUserOrganization` ve `null`** (`:161-164`) - ghi de moi gia tri caller da dat cho nhom cot Modified.
- Goi `DetectChangesAudit(audit)` khi `auditLog` khac `null`, nhung ham nay **luon tra ve danh sach rong** (`WriteDbContext.cs:201-353`, than ham bi comment `NOT SUPPORT`) nen **khong sinh ban ghi audit log nao**.
- Chi khi `SaveChangesAsync` tra ve `> 0` moi goi `OnAfterSaveChanges` (`WriteDbContext.cs:88-91`), trong do `DispatchDomainEvents` publish domain event cua cac entity **ke thua lop `Aggregate`** roi goi `ChangeTracker.Clear()` (`WriteDbContext.cs:421-433`). Voi overload nay context la noi bo nen `ChangeTracker.Clear()` khong anh huong caller.

**Mutate `entityConvert`** (doi tuong noi bo) - `entity` dau vao khong bi mutate boi lop nay, nhung vi `MapUsingExpression` copy **tham chieu** cho cac thuoc tinh kieu reference, cac object long nhau la dung chung giua `entity` va `entityConvert`.

**Error handling** - `try/catch` nam trong `CoreSQLWriteHelper.SaveAsync` (khong nam trong `CoreSQLTenant.cs`) va **chi bat `DbUpdateConcurrencyException`** (log `FailLogic` roi tra `0`). `DbUpdateException`, `SqlException` va moi exception khac van nem ra caller. `_pipelineWrite` retry toi da **1 lan** va **chi** voi `SqlException` co `Number` thuoc `WriteSafeRetrySqlErrors = {233, 1205, 40613, 49918, 49919, 49920}` (`SqlResiliencePolicyFactory.cs:44-52, 241-259`); co the nem `BrokenCircuitException`. `MapUsingExpression` bat exception cho tung binding va bo qua thuoc tinh loi (`ProjectToExtensions.cs:174-177`), khong nem ra.

**Khi nao NEN dung** - Insert mot ban ghi doc lap, khong can transaction chung voi thao tac khac, va khong can lay lai gia tri do DB sinh (identity, computed column).

**Khi nao KHONG dung** -
- Khi can khoa chinh vua sinh: overload nay chi tra ve `int`. Dung 2.16 de nhan `(int Result, TEntityFrom Data)`.
- Khi can nam trong transaction cung voi thao tac khac: ham tu tao context rieng va `SaveChangesAsync` ngay. Dung 2.16 voi `DBContextWrite` do caller quan ly.
- Khi `TEntityTo` khong co constructor khong tham so hoac la abstract: `MapUsingExpression` dung `Expression.New(typeof(TTo))` (`ProjectToExtensions.cs:183`) se nem exception.
- Khi `TEntityFrom` va `TEntityTo` co cac thuoc tinh cung ten nhung **khac kieu**: `MapUsingExpression` chi bind khi `sourceProp.PropertyType == targetProp.PropertyType` (`ProjectToExtensions.cs:157-160`), cac thuoc tinh khac kieu se bi bo qua am tham -> **ghi gia tri mac dinh (`null`/`0`) vao DB**.
- Khi `TEntityFrom` co thuoc tinh chi doc (get-only): `MapUsingExpression` yeu cau `sourceProp.CanWrite` (`:157`) nen thuoc tinh chi doc **khong** duoc map.

**Gioi han** -
- Guard `entityConvert is null` (`:702`) **thuc te la code khong bao gio chay**: `MapUsingExpression` luon tra ve ket qua cua `Expression.MemberInit(Expression.New(typeof(TTo)), bindings)` (`ProjectToExtensions.cs:183-187`), tuc luon la mot instance moi, khong bao gio `null`. Kiem tra nay khong bao ve duoc gi.
- `MapUsingExpression` **compile expression tree moi cho moi lan goi** (`.Compile()` tai `ProjectToExtensions.cs:185`), khong cache -> chi phi dang ke.
- Retry cua `_pipelineWrite` bao boc `SaveChangesAsync`. Rui ro "insert trung" **da giam dang ke**: retry ghi nay chi xay ra voi `WriteSafeRetrySqlErrors` (chac chan chua thuc thi hoac da rollback, theo comment trong `SqlResiliencePolicyFactory.cs:38-43`), **khong con** retry `-1`/`64` (mat ket noi giua chung) va `SocketException`. Van khong co idempotency key trong code; do an toan cua cac ma loi trong `WriteSafeRetrySqlErrors` la theo ghi chu cua code, khong kiem chung duoc tu day.
- Khong tu mo transaction; neu `SaveChangesAsync` ghi nhieu bang, EF Core tu bao boc trong transaction noi bo, nhung khong the mo rong ra thao tac ngoai.

---

### 2.16 CreateAsync (TEntityFrom, DBContextWrite, AuditModel, CancellationToken)

**Signature**

```csharp
public virtual async Task<(int Result, TEntityFrom Data)> CreateAsync(
    TEntityFrom entity,
    DBContextWrite context,
    AuditModel auditLog = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Giong 2.15 nhung dung `context` do caller cung cap va tra ve ca doi tuong sau khi ghi (de lay gia tri do DB sinh) (`CoreSQLTenant.cs:739-785`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `entity` | `TEntityFrom` | Co | `entity is null` -> log + `return (0, null)` (`:747-752`) | Khong co |
| `context` | `DBContextWrite` | Co | **Khong null-check.** `null` gay `NullReferenceException` tai `:775` | Khong co |
| `auditLog` | `AuditModel` | Khong | Khong validate | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`:745`) | `default` |

**Output** - `Task<(int Result, TEntityFrom Data)>`.
- `entity` la `null`: `(Result: 0, Data: null)` (`:751`).
- `entityConvert` la `null`: `(Result: 0, Data: entity)` - tra ve **chinh entity dau vao** (`:764`).
- `SaveAsync` tra ve `0` (ke ca do `DbUpdateConcurrencyException` bi bat): `(Result: 0, Data: entity)` - tra ve **entity dau vao**, khong phai entity da ghi (`:782-783`).
- Thanh cong (`result != 0`): `(Result: result, Data: entityConvert.ProjectTo<TEntityTo, TEntityFrom>())` - doi tuong `TEntityFrom` **moi**, mang cac gia tri sau `SaveChanges` (bao gom khoa chinh do DB sinh) (`:784`).

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` (`:745`).
2. Guard `entity is null` -> log + `return (0, null)` (`:747-752`).
3. Lay `domainEvents` neu `entity is IAggregate` (`:754-755`).
4. `entityConvert = MapUsingExpression<TEntityFrom, TEntityTo>(entity)` (`:757-758`).
5. Guard `entityConvert is null` -> log + `return (0, entity)` (`:760-765`).
6. `DomainEvents.AddRange(domainEvents)` neu `entityConvert is IAggregate` (`:768-771`).
7. `context.Set<TEntityTo>().AddAsync(entityConvert, cancellationToken)` (`:775-776`).
8. `CoreSQLWriteHelper.SaveAsync(context, _pipelineWrite, _logger, auditLog, cancellationToken)` (`:778-780`): **neu `context.Database.CurrentTransaction != null`** (caller da `BeginTransactionAsync`) thi **bo qua pipeline** - khong retry, khong circuit breaker - va goi `context.SaveChangesAsync(audit, ct)` truc tiep (`CoreSQLWriteHelper.cs:94-98`); nguoc lai qua `_pipelineWrite`. `DbUpdateConcurrencyException` o ca hai nhanh duoc bat -> log + `0`.
9. `result is 0` -> `(0, entity)`; nguoc lai `(result, entityConvert.ProjectTo<TEntityTo, TEntityFrom>())` (`:782-784`).

**Side effect** - **Ghi DB (INSERT)** thong qua `context` cua caller. Ghi log khi guard chan (`:749`, `:762`) va khi xung dot concurrency. Them entity vao `ChangeTracker` cua `context` (thay doi state doi tuong dung chung). Goi `SaveChangesAsync` **ngay**, keo theo dien cot audit + publish domain event (`WriteDbContext.cs:75-93`). **Khong** dispose `context` - trach nhiem cua caller.

> [!WARNING]
> **Side effect nang nhat cua overload nay: `ChangeTracker` cua `context` bi xoa sach.**
> Khi `SaveChangesAsync` tra ve `> 0`, `OnAfterSaveChanges` -> `DispatchDomainEvents` goi `ChangeTracker.Clear()` (`WriteDbContext.cs:433`) - **truoc** ca khi kiem tra co domain event hay khong, tuc **luon chay**. Moi entity khac ma caller da `Add`/`Attach`/doc len tren cung `context` deu bi detach; cac thay doi chua luu cua chung bi mat va cac lan `SaveChangesAsync` sau se khong ghi gi. Khong dung overload nay giua mot unit-of-work nhieu buoc tren cung `context` neu chua kiem chung diem nay.

**Error handling** - `NullReferenceException` neu `context` la `null`. `DbUpdateConcurrencyException` duoc bat trong `SaveAsync` -> log + `Result = 0` (khong nem ra). `DbUpdateException` nem ra caller (entity da nam trong `ChangeTracker` cua caller, caller phai tu don). Khi `context` **khong** co transaction: `_pipelineWrite` retry 1 lan chi voi `WriteSafeRetrySqlErrors`; khi co transaction cua caller: **khong retry**.

**Khi nao NEN dung** - Khi can khoa chinh / gia tri computed sau khi insert; khi muon insert nhieu entity khac nhau tren cung mot `DBContextWrite` (va tu quan ly `IDbContextTransaction`).

**Khi nao KHONG dung** -
- Khi ky vong ham **khong** commit ngay: du XML doc noi "lưu vào cơ sở dữ liệu theo cùng một transaction" (`:731`), than ham **goi `SaveChangesAsync` ngay** (`:778-780`). Chi nam trong transaction chung neu caller da tu `BeginTransactionAsync` truoc do; **lop nay khong mo transaction**.
- Khi khong co san `DBContextWrite`: khong null-check.
- Khi muon phan biet "khong ghi duoc" voi "ghi duoc nhung 0 dong" voi "xung dot concurrency": ca ba deu cho `Result = 0` (chi khac nhau o log).

**Gioi han** -
- Khi that bai, `Data` tra ve **entity dau vao** (`:783`) chu khong phai `null`, de gay ngo nhan la da ghi thanh cong neu caller chi kiem tra `Data != null`.
- `Data` khi thanh cong la doi tuong **moi** do `ProjectTo` tao, khong phai `entity` dau vao; moi thay doi caller lam tren `entity` sau do se khong phan anh vao `Data` va nguoc lai.
- `ProjectTo` chi copy thuoc tinh **cung ten va ghi duoc** (`ProjectToExtensions.cs:47-54`); khoa chinh do DB sinh chi lay lai duoc neu `TEntityFrom` co thuoc tinh cung ten va `set` duoc.
- Guard `entityConvert is null` la code khong bao gio chay (xem 2.15).
- Khi `context` dang trong transaction cua caller, loi transient (vi du deadlock `1205`) **khong** duoc retry o lop nay: transaction da bi server rollback, caller phai tu xu ly (comment trong `CoreSQLWriteHelper.cs:76-78`).

---

### 2.17 CreateAsync (IEnumerable&lt;TEntityFrom&gt;, AuditModel, CancellationToken)

**Signature**

```csharp
public virtual async Task<int> CreateAsync(
    IEnumerable<TEntityFrom> entities,
    AuditModel auditLog = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Anh xa tung phan tu sang `TEntityTo`, `AddRangeAsync` vao `DBContextWrite` moi tao, `CoreSQLWriteHelper.SaveAsync` mot lan (`SaveChangesAsync(audit)`); tra ve so ban ghi bi anh huong (`CoreSQLTenant.cs:795-853`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `entities` | `IEnumerable<TEntityFrom>` | Co | Materialize 1 lan o dau ham: `entities = entities as IReadOnlyCollection<TEntityFrom> ?? entities?.ToList()` (`:802`); sau do `entities.IsNullOrEmpty()` -> log + `return default` (`:804-809`). `IsNullOrEmpty` xu ly ca `null` (`CollectionHelpers.cs:14`) | Khong co |
| `auditLog` | `AuditModel` | Khong | Khong validate | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`:800`) | `default` |

**Output** - `Task<int>`.
- `entities` null/rong: `default`, tuc `0` (`:808`).
- Sau khi map, `entitiesConvert` rong: `0` (`:837`).
- Thanh cong: so ban ghi bi anh huong.
- `SaveChangesAsync` tra ve `0` hoac `DbUpdateConcurrencyException` bi bat: `0`.

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` (`:800`).
2. Materialize `entities` (`:802`): neu da la `IReadOnlyCollection<TEntityFrom>` (vi du `List<T>`, mang) thi giu nguyen, nguoc lai `ToList()` - **tranh duyet nhieu lan** mot `IEnumerable` lazy.
3. Guard `entities.IsNullOrEmpty()` -> log + `return default` (`:804-809`).
4. `foreach` tung `entity` (`:813-831`):
   a. Lay `domainEvents` neu `entity is IAggregate` (`:815-816`).
   b. `entityConvert = MapUsingExpression<TEntityFrom, TEntityTo>(entity)` (`:818-819`).
   c. Neu `entityConvert is not null`: `DomainEvents.AddRange` neu la `IAggregate` (`:824-827`), roi `entitiesConvert.Add(entityConvert)` (`:829`). **Neu `null` thi bo qua am tham, khong log** (`:821`).
5. Guard `entitiesConvert.IsNullOrEmpty()` -> log + `return 0` (`:833-838`).
6. Tao `DBContextWrite` moi (`:842-843`).
7. `Set<TEntityTo>().AddRangeAsync(entitiesConvert, cancellationToken)` (`:845-846`).
8. `CoreSQLWriteHelper.SaveAsync(createDbContext, _pipelineWrite, _logger, auditLog, cancellationToken)` (`:848-850`).

**Side effect** - **Ghi DB (INSERT nhieu dong trong mot `SaveChanges`)**. Ghi log khi guard chan (`:806`, `:835`) va khi xung dot concurrency. Tao va dispose `DBContextWrite`. Dien cot audit (`OnBeforeSaveChanges`) + publish domain event qua `WriteDbContext`; **khong sinh ban ghi audit log** (xem 2.15). Mutate cac `entityConvert` noi bo. Neu `entities` la `IEnumerable` lazy, no bi **enumerate het mot lan** (`ToList()`).

**Error handling** - Nhu 2.15 (`try/catch` chi nam trong `CoreSQLWriteHelper.SaveAsync`, chi bat `DbUpdateConcurrencyException`). Neu mot phan tu gay loi khi ghi, **toan bo `SaveChanges` roll back** (EF Core tu bao boc transaction). `_pipelineWrite` retry 1 lan chi voi `WriteSafeRetrySqlErrors`. `MapUsingExpression` bo qua thuoc tinh loi khong nem.

**Khi nao NEN dung** - Insert lo nho den trung binh (vai chuc den vai tram ban ghi) can tinh nguyen tu (all-or-nothing) va co audit.

**Khi nao KHONG dung** -
- Khi so luong rat lon (hang chuc nghin): khong co batching/chunking, khong dung `BulkInsert`; `AddRangeAsync` + `SaveChangesAsync` mot lan de gay timeout va phinh `ChangeTracker`.
- Khi can biet ban ghi nao khong map duoc: phan tu map ra `null` bi bo qua **khong ghi log** (`:821`), so ban ghi ghi duoc co the it hon so phan tu dau vao ma khong co canh bao.
- Khi can lay lai khoa chinh: chi tra ve `int`. Dung 2.18.
- Khi can transaction chung voi thao tac khac: dung 2.18.

**Gioi han** - `MapUsingExpression` **compile lai expression tree cho tung phan tu** trong vong lap (`:818-819` -> `ProjectToExtensions.cs:185`) -> chi phi CPU tang tuyen tinh, la diem nghen ro rang khi lo lon. Van de "duyet `entities` nhieu lan" **da duoc giai quyet** boi buoc materialize (`:802`) (xem muc 3, van de 20); chi con mot chi phi nho la `ToList()` cho nguon khong phai `IReadOnlyCollection`. Khong co gioi han so phan tu.

---

### 2.18 CreateAsync (IEnumerable&lt;TEntityFrom&gt;, DBContextWrite, AuditModel, CancellationToken)

**Signature**

```csharp
public virtual async Task<(int Result, IEnumerable<TEntityFrom> Data)> CreateAsync(
    IEnumerable<TEntityFrom> entities,
    DBContextWrite context,
    AuditModel auditLog = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Giong 2.17 nhung dung `context` do caller cung cap va tra ve ca danh sach sau khi ghi (`CoreSQLTenant.cs:864-922`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `entities` | `IEnumerable<TEntityFrom>` | Co | Materialize 1 lan (`:872`); `entities.IsNullOrEmpty()` -> log + `return (0, null)` (`:874-879`) | Khong co |
| `context` | `DBContextWrite` | Co | **Khong null-check.** `null` gay `NullReferenceException` tai `:912` | Khong co |
| `auditLog` | `AuditModel` | Khong | Khong validate | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`:870`) | `default` |

**Output** - `Task<(int Result, IEnumerable<TEntityFrom> Data)>`.
- `entities` null/rong: `(Result: 0, Data: null)` (`:878`).
- Sau map, `entitiesConvert` rong: `(Result: 0, Data: null)` (`:907`).
- `SaveAsync` tra ve `0` (ke ca xung dot concurrency): `(Result: 0, Data: [])` - **list rong**, khac voi hai truong hop tren tra ve `null` (`:919-920`).
- Thanh cong: `(Result: result, Data: entitiesConvert.ProjectTo<TEntityTo, TEntityFrom>())` (`:921`).

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` (`:870`).
2. Materialize `entities` (`:872`).
3. Guard `entities.IsNullOrEmpty()` -> log + `return (0, null)` (`:874-879`).
4. `foreach` map tung phan tu, bo qua am tham phan tu map ra `null` (`:883-901`).
5. Guard `entitiesConvert.IsNullOrEmpty()` -> log + `return (0, null)` (`:903-908`).
6. `context.Set<TEntityTo>().AddRangeAsync(entitiesConvert, cancellationToken)` (`:912-913`).
7. `CoreSQLWriteHelper.SaveAsync(context, _pipelineWrite, _logger, auditLog, cancellationToken)` (`:915-917`): bo qua pipeline neu `context.Database.CurrentTransaction != null` (nhu 2.16).
8. `result is 0` -> `(0, [])`; nguoc lai `(result, entitiesConvert.ProjectTo<TEntityTo, TEntityFrom>())` (`:919-921`).

**Side effect** - **Ghi DB (INSERT)** qua `context` cua caller. Ghi log khi guard chan (`:876`, `:905`) va khi xung dot concurrency. Them nhieu entity vao `ChangeTracker` cua `context`. `SaveChangesAsync` chay ngay, keo theo dien cot audit + publish domain event. Khong dispose `context`. **Khi `result > 0`, `ChangeTracker` cua `context` bi `Clear()`** (`WriteDbContext.cs:433`) - xem canh bao o 2.16.

**Error handling** - `NullReferenceException` neu `context` la `null`. `DbUpdateConcurrencyException` -> log + `Result = 0`. `DbUpdateException` nem ra caller, `ChangeTracker` cua caller van con entity o trang thai `Added`. `_pipelineWrite` retry 1 lan chi voi `WriteSafeRetrySqlErrors`, **khong retry** khi `context` dang trong transaction cua caller.

**Khi nao NEN dung** - Insert lo trong cung transaction voi cac thao tac khac (caller tu `BeginTransactionAsync`), va can lay lai gia tri do DB sinh cho tung ban ghi.

**Khi nao KHONG dung** -
- Khi ky vong ham chi `Add` ma khong commit: than ham goi `SaveChangesAsync` ngay (`:915-917`), du ten va XML doc goi y "theo cùng một transaction" (`:856`).
- Khi lo rat lon: khong batching.
- Khi caller chi kiem tra `Data != null` de biet thanh cong: gia tri `null` va `[]` deu ung voi `Result = 0`, khong nhat quan.

**Gioi han** - Bat doi xung `Data` giua cac nhanh loi (`null` vs `[]`). `MapUsingExpression` compile lai cho tung phan tu. `ProjectTo` chay reflection cho tung phan tu ket qua. Phan tu map that bai bi bo qua khong log.

---

### 2.19 UpdateAsync (TEntityFrom, AuditModel, CancellationToken)

**Signature**

```csharp
public virtual async Task<int> UpdateAsync(
    TEntityFrom entity,
    AuditModel auditLog = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Anh xa `entity` sang `TEntityTo`, goi `CoreSQLWriteHelper.ApplyUpdate` (`DbSet<TEntityTo>.Update` + giu nguyen cot `Created*`) tren `DBContextWrite` moi tao, roi `CoreSQLWriteHelper.SaveAsync` (`SaveChangesAsync(audit)`); tra ve so ban ghi bi anh huong (`CoreSQLTenant.cs:932-977`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `entity` | `TEntityFrom` | Co | `entity is null` -> log + `return 0` (`:939-944`). **Khong kiem tra khoa chinh co gia tri hay khong** | Khong co |
| `auditLog` | `AuditModel` | Khong | Khong validate | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`:937`) | `default` |

**Output** - `Task<int>`.
- `entity` la `null`: `0` (`:943`).
- `entityConvert` la `null`: `0` (`:956`) - code khong bao gio chay.
- Thanh cong: so ban ghi bi anh huong.
- `SaveChangesAsync` tra ve `0`: `0`.
- `DbUpdateConcurrencyException` (vi du khong tim thay dong can update, hoac `RowVersion` lech): **`0`**, kem log `FailLogic` (`CoreSQLWriteHelper.cs:106-111`) - **khong con nem ra** nhu ban truoc.

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` (`:937`).
2. Guard `entity is null` -> log + `return 0` (`:939-944`).
3. Lay `domainEvents` neu `entity is IAggregate` (`:946-947`).
4. `entityConvert = MapUsingExpression<TEntityFrom, TEntityTo>(entity)` (`:949-950`).
5. Guard `entityConvert is null` -> log + `return 0` (`:952-957`).
6. `DomainEvents.AddRange(domainEvents)` neu `entityConvert is IAggregate` (`:960-963`).
7. Tao `DBContextWrite` moi (`:967-968`).
8. `CoreSQLWriteHelper.ApplyUpdate(createDbContext, entityConvert)` (`:970`): `context.Set<TEntityTo>().Update(entity)` (danh dau **toan bo** thuoc tinh `Modified`) roi voi moi cot trong `CreationColumns` (`CreatedUser`, `CreatedDate`, `CreatedUserCode`, `CreatedUserOrganization`, `CreatedUserRegionId`, `CreatedUserLocationId`, `CreatedUserBranchId`) ma metadata EF cua `TEntityTo` **co** (`entry.Metadata.FindProperty(column) is not null`, ten phan biet hoa thuong) thi dat `IsModified = false` (`CoreSQLWriteHelper.cs:21-47`).
9. `CoreSQLWriteHelper.SaveAsync(createDbContext, _pipelineWrite, _logger, auditLog, cancellationToken)` (`:972-974`).

**Side effect** - **Ghi DB (UPDATE)**. Ghi log khi guard chan (`:941`, `:954`) va khi xung dot concurrency. Tao va dispose `DBContextWrite`. Publish domain event qua `WriteDbContext`; **khong sinh ban ghi audit log** (xem 2.15). UPDATE ghi **moi cot tru cac cot `Created*`** (cac cot `Created*` ton tai trong `TEntityTo` khong nam trong cau lenh UPDATE).

> [!IMPORTANT]
> **Cac cot `Modified*` chi duoc dien khi `auditLog` khac `null`.** `OnBeforeSaveChanges` thoat som o nhanh `EntityState.Modified` neu `audit is null` (`WriteDbContext.cs:168-173`). Ket hop voi full-row update, goi `UpdateAsync(entity)` ma khong truyen `auditLog` se **ghi de gia tri cua `entityConvert`** (thuong la `null` neu `TEntityFrom` khong mang cac cot nay) len `ModifiedUser`/`ModifiedDate`/`ModifiedUserCode`/`ModifiedUserOrganization` trong DB.
> **Nhom cot `Created*` KHONG con bi ghi de**: `ApplyUpdate` danh dau cac cot nay khong modified (`CoreSQLWriteHelper.cs:40-46`), nen gia tri trong DB duoc giu nguyen du `entityConvert` mang `null`. Dieu nay chi dung neu `TEntityTo` co cac cot do trong metadata EF (ten chinh xac); cot `Created*` ten khac khong duoc bao ve.

**Error handling** - `try/catch` nam trong `CoreSQLWriteHelper.SaveAsync`, chi bat `DbUpdateConcurrencyException` (-> log + `0`). Cac exception khac (`DbUpdateException`, `SqlException`) nem ra caller. `_pipelineWrite` retry 1 lan chi voi `WriteSafeRetrySqlErrors`.

**Khi nao NEN dung** - Cap nhat toan bo ban ghi khi da co day du **moi** gia tri cot can luu, khong can transaction chung. Duoc phep khi `entity` khong mang cac cot `Created*` (chung duoc giu nguyen).

**Khi nao KHONG dung** -
- **Khi chi muon cap nhat mot vai cot (partial update).** `ApplyUpdate` danh dau moi cot (tru `Created*`) la modified, va `entityConvert` la doi tuong **moi** do `MapUsingExpression` tao ra: moi thuoc tinh khong map duoc (khac kieu, source chi doc, khac ten) se giu gia tri mac dinh (`null`/`0`/`DateTime.MinValue`) va **duoc ghi de len DB**. Day van la rui ro mat du lieu cao nhat cua API nay (`:949-950` ket hop `:970`); viec giu `Created*` chi giam mot phan.
- Khi khoa chinh chua co gia tri: `Update` tren entity detached voi khoa chinh mac dinh se bi EF Core coi la `Added` -> INSERT thay vi UPDATE. Khong co guard nao chan. Hanh vi cua buoc `IsModified = false` cho cot `Created*` trong truong hop entity thanh `Added` **chua duoc kiem chung** tu source code.
- Khi ban ghi co the da bi xoa mem: khong kiem tra `IsDeleted`.
- Khi can phan biet "khong tim thay dong de update" voi "that bai khac": `DbUpdateConcurrencyException` gio chi cho `0` + log, khong con exception de caller bat.
- Khi can transaction chung: dung 2.20.

**Gioi han** - Khong kiem tra su ton tai cua ban ghi truoc khi update. Khong ho tro optimistic concurrency tuong minh o lop nay (phu thuoc cau hinh `RowVersion` cua entity - **khong xac dinh duoc tu source code** cua lop nay), nhung xung dot concurrency neu xay ra se bi nuot thanh `0`. Guard `entityConvert is null` la code khong bao gio chay. `MapUsingExpression` compile expression tree moi lan goi. `ApplyUpdate` khong bao ve cac cot khac `Created*` (vi du `IsDeleted`, `Modified*`).

---

### 2.20 UpdateAsync (TEntityFrom, DBContextWrite, AuditModel, CancellationToken)

**Signature**

```csharp
public virtual async Task<(int Result, TEntityFrom Data)> UpdateAsync(
    TEntityFrom entity,
    DBContextWrite context,
    AuditModel auditLog = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Giong 2.19 nhung dung `context` cua caller va tra ve ca doi tuong sau khi cap nhat (`CoreSQLTenant.cs:988-1033`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `entity` | `TEntityFrom` | Co | `entity is null` -> log + `return (0, null)` (`:996-1001`) | Khong co |
| `context` | `DBContextWrite` | Co | **Khong null-check.** `null` gay `NullReferenceException` ben trong `ApplyUpdate` (`context.Set<TEntity>()`, `CoreSQLWriteHelper.cs:38`) khi goi tai `:1024` | Khong co |
| `auditLog` | `AuditModel` | Khong | Khong validate | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`:994`) | `default` |

**Output** - `Task<(int Result, TEntityFrom Data)>`.
- `entity` la `null`: `(Result: 0, Data: null)` (`:1000`).
- `entityConvert` la `null`: `(Result: 0, Data: entity)` (`:1013`) - code khong bao gio chay.
- `SaveAsync` tra ve `0` (ke ca xung dot concurrency): `(Result: 0, Data: entity)` - entity dau vao (`:1030-1031`).
- Thanh cong: `(Result: result, Data: entityConvert.ProjectTo<TEntityTo, TEntityFrom>())` (`:1032`).

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` (`:994`).
2. Guard `entity is null` -> log + `return (0, null)` (`:996-1001`).
3. Lay `domainEvents` neu `entity is IAggregate` (`:1003-1004`).
4. `entityConvert = MapUsingExpression<TEntityFrom, TEntityTo>(entity)` (`:1006-1007`).
5. Guard `entityConvert is null` -> log + `return (0, entity)` (`:1009-1014`).
6. `DomainEvents.AddRange(domainEvents)` neu la `IAggregate` (`:1017-1020`).
7. `CoreSQLWriteHelper.ApplyUpdate(context, entityConvert)` (`:1024`) - giu cot `Created*` nhu 2.19.
8. `CoreSQLWriteHelper.SaveAsync(context, _pipelineWrite, _logger, auditLog, cancellationToken)` (`:1026-1028`): bo qua pipeline neu `context.Database.CurrentTransaction != null`.
9. `result is 0` -> `(0, entity)`; nguoc lai `(result, entityConvert.ProjectTo<TEntityTo, TEntityFrom>())` (`:1030-1032`).

**Side effect** - **Ghi DB (UPDATE)** qua `context` cua caller. Ghi log khi guard chan (`:998`, `:1011`) va khi xung dot concurrency. Thay doi `ChangeTracker` cua `context` (danh dau entity `Modified`, tru cot `Created*`). `SaveChangesAsync` chay ngay. Khong dispose `context`. **Khi `result > 0`, `ChangeTracker` cua `context` bi `Clear()`** (`WriteDbContext.cs:433`) - xem canh bao o 2.16. Cac cot `Modified*` chi duoc dien khi `auditLog` khac `null` - xem canh bao o 2.19.

**Error handling** - `NullReferenceException` neu `context` la `null`. `InvalidOperationException` neu `context` da track mot instance khac cung khoa chinh (`entityConvert` la instance moi). `DbUpdateConcurrencyException` duoc bat -> log + `Result = 0`. Khi khong co transaction: `_pipelineWrite` retry 1 lan chi voi `WriteSafeRetrySqlErrors`; khi co transaction cua caller: khong retry.

**Khi nao NEN dung** - Update trong cung transaction voi thao tac khac (caller tu mo transaction), va can doi tuong ket qua sau cap nhat.

**Khi nao KHONG dung** -
- **Khi `context` da dang track ban ghi cung khoa chinh** (vi du vua doc len tu `context` do): `Update(entityConvert)` voi instance moi se nem `InvalidOperationException` do trung khoa trong `ChangeTracker`.
- Khi chi muon cap nhat mot vai cot: xem canh bao mat du lieu o 2.19.
- Khi ky vong khong commit ngay: `SaveChangesAsync` duoc goi ngay tai `:1026-1028`.

**Gioi han** - Khi that bai, `Data` la entity dau vao (`:1031`), de gay ngo nhan. `Data` khi thanh cong la doi tuong moi (khong cung tham chieu voi `entity`). Guard `entityConvert is null` khong bao gio chay. Van la full-row update (tru `Created*`). Trong transaction cua caller, loi transient khong duoc retry; xung dot concurrency khong con lam transaction cua caller nhan exception ma chi nhan `Result = 0` - caller phai tu kiem tra `Result` de quyet dinh rollback.

---

### 2.21 UpdateAsync (IEnumerable&lt;TEntityFrom&gt;, AuditModel, CancellationToken)

**Signature**

```csharp
public virtual async Task<int> UpdateAsync(
    IEnumerable<TEntityFrom> entities,
    AuditModel auditLog = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Anh xa tung phan tu sang `TEntityTo`, `CoreSQLWriteHelper.ApplyUpdateRange` (goi `ApplyUpdate` cho tung phan tu, giu nguyen cot `Created*`) tren `DBContextWrite` moi tao, `CoreSQLWriteHelper.SaveAsync` mot lan (`CoreSQLTenant.cs:1043-1100`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `entities` | `IEnumerable<TEntityFrom>` | Co | Materialize 1 lan (`:1050`); `entities.IsNullOrEmpty()` -> log + `return 0` (`:1052-1057`) | Khong co |
| `auditLog` | `AuditModel` | Khong | Khong validate | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`:1048`) | `default` |

**Output** - `Task<int>`.
- `entities` null/rong: `0` (`:1056`).
- Sau map, `entitiesConvert` rong: `0` (`:1085`).
- Thanh cong: so ban ghi bi anh huong.
- `SaveChangesAsync` tra ve `0` hoac `DbUpdateConcurrencyException` bi bat: `0`.

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` (`:1048`).
2. Materialize `entities` (`:1050`).
3. Guard `entities.IsNullOrEmpty()` -> log + `return 0` (`:1052-1057`).
4. `foreach` map tung phan tu, chuyen tiep domain event; phan tu map ra `null` bi bo qua am tham (`:1061-1079`).
5. Guard `entitiesConvert.IsNullOrEmpty()` -> log + `return 0` (`:1081-1086`).
6. Tao `DBContextWrite` moi (`:1088-1089`).
7. `CoreSQLWriteHelper.ApplyUpdateRange(createDbContext, entitiesConvert)` (`:1093`): voi tung phan tu goi `ApplyUpdate` (`CoreSQLWriteHelper.cs:53-59`) - `Update` + giu cot `Created*`. **Khong con dung `UpdateRange`**.
8. `CoreSQLWriteHelper.SaveAsync(createDbContext, _pipelineWrite, _logger, auditLog, cancellationToken)` (`:1095-1097`).

**Side effect** - **Ghi DB (UPDATE nhieu dong trong mot `SaveChanges`)**. Ghi log khi guard chan (`:1054`, `:1083`) va khi xung dot concurrency. Tao va dispose `DBContextWrite`. Publish domain event; **khong sinh ban ghi audit log** (xem 2.15). Cac cot `Modified*` chi duoc dien khi `auditLog` khac `null` - xem canh bao o 2.19, nhan len theo so phan tu. Cac cot `Created*` duoc giu nguyen cho moi phan tu.

**Error handling** - Nhu 2.19. Neu mot dong that bai bang `DbUpdateException`, toan bo `SaveChanges` roll back. `DbUpdateConcurrencyException` (mot dong bat ky) -> log + `0`. `_pipelineWrite` retry 1 lan chi voi `WriteSafeRetrySqlErrors`.

**Khi nao NEN dung** - Cap nhat lo nho/trung binh voi day du gia tri moi cot, can tinh nguyen tu.

**Khi nao KHONG dung** -
- Khi la partial update: rui ro ghi de gia tri mac dinh nhu 2.19 (tru `Created*`), nhan len theo so phan tu.
- Khi lo rat lon: khong batching, `ApplyUpdateRange` giu toan bo entity trong `ChangeTracker`.
- Khi mot so phan tu chua co khoa chinh: se bi EF Core coi la `Added` -> INSERT ngoai y muon.
- Khi can biet phan tu nao khong map duoc: bi bo qua khong log.
- Khi can biet dong nao gay xung dot: chi nhan `0` toan cuc.

**Gioi han** - `MapUsingExpression` compile lai cho tung phan tu (`:1066-1067`). Khong gioi han so phan tu. Full-row update cho moi phan tu (tru `Created*`). `ApplyUpdateRange` goi `ApplyUpdate` trong vong lap nen chi phi tra cuu metadata `CreationColumns` nhan len theo so phan tu.

---

### 2.22 UpdateAsync (IEnumerable&lt;TEntityFrom&gt;, DBContextWrite, AuditModel, CancellationToken)

**Signature**

```csharp
public virtual async Task<(int Result, IEnumerable<TEntityFrom> Data)> UpdateAsync(
    IEnumerable<TEntityFrom> entities,
    DBContextWrite context,
    AuditModel auditLog = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** - Giong 2.21 nhung dung `context` cua caller va tra ve ca danh sach ket qua (`CoreSQLTenant.cs:1111-1168`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `entities` | `IEnumerable<TEntityFrom>` | Co | Materialize 1 lan (`:1119`); `entities.IsNullOrEmpty()` -> log + `return (0, null)` (`:1121-1126`) | Khong co |
| `context` | `DBContextWrite` | Co | **Khong null-check.** `null` gay `NullReferenceException` ben trong `ApplyUpdate` khi goi tai `:1159` | Khong co |
| `auditLog` | `AuditModel` | Khong | Khong validate | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`:1117`) | `default` |

**Output** - `Task<(int Result, IEnumerable<TEntityFrom> Data)>`.
- `entities` null/rong: `(Result: 0, Data: null)` (`:1125`).
- Sau map, `entitiesConvert` rong: `(Result: 0, Data: null)` (`:1154`).
- `SaveAsync` tra ve `0` (ke ca xung dot concurrency): `(Result: 0, Data: entities)` - **danh sach dau vao (da materialize)**, khac 2.18 tra ve `[]` (`:1165-1166`).
- Thanh cong: `(Result: result, Data: entitiesConvert.ProjectTo<TEntityTo, TEntityFrom>())` (`:1167`).

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` (`:1117`).
2. Materialize `entities` (`:1119`).
3. Guard `entities.IsNullOrEmpty()` -> log + `return (0, null)` (`:1121-1126`).
4. `foreach` map tung phan tu, chuyen tiep domain event; phan tu `null` bi bo qua am tham (`:1130-1148`).
5. Guard `entitiesConvert is null || entitiesConvert.Count <= 0` -> log + `return (0, null)` (`:1150-1155`). **Luu y**: day la kiem tra tuong minh, khong dung `IsNullOrEmpty()` nhu cac overload khac; hanh vi tuong duong.
6. `CoreSQLWriteHelper.ApplyUpdateRange(context, entitiesConvert)` (`:1159`).
7. `CoreSQLWriteHelper.SaveAsync(context, _pipelineWrite, _logger, auditLog, cancellationToken)` (`:1161-1163`): bo qua pipeline neu `context.Database.CurrentTransaction != null`.
8. `result is 0` -> `(0, entities)`; nguoc lai `(result, entitiesConvert.ProjectTo<TEntityTo, TEntityFrom>())` (`:1165-1167`).

**Side effect** - **Ghi DB (UPDATE)** qua `context` cua caller. Ghi log khi guard chan (`:1123`, `:1152`) va khi xung dot concurrency. Thay doi `ChangeTracker` cua `context`. `SaveChangesAsync` chay ngay. Khong dispose `context`. **Khi `result > 0`, `ChangeTracker` cua `context` bi `Clear()`** (`WriteDbContext.cs:433`) - xem canh bao o 2.16. Cac cot `Modified*` chi duoc dien khi `auditLog` khac `null` - xem canh bao o 2.19. Cac cot `Created*` duoc giu nguyen.

**Error handling** - `NullReferenceException` neu `context` la `null`. `InvalidOperationException` neu `context` da track ban ghi cung khoa chinh. `DbUpdateConcurrencyException` -> log + `Result = 0`. `_pipelineWrite` retry 1 lan chi voi `WriteSafeRetrySqlErrors` (khong retry neu co transaction cua caller).

**Khi nao NEN dung** - Cap nhat lo trong cung transaction voi thao tac khac va can danh sach ket qua sau cap nhat.

**Khi nao KHONG dung** -
- Khi la partial update (rui ro mat du lieu, xem 2.19).
- Khi ky vong khong commit ngay.
- Khi `context` da track cac ban ghi lien quan.
- Khi caller phan biet thanh/that bai qua `Data`: `Data` co the la `null` (guard) hoac chinh `entities` (that bai) - khong nhat quan.

**Gioi han** - `MapUsingExpression` compile lai cho tung phan tu. Khong batching. `Data` khi that bai la danh sach dau vao chu khong phai `[]` - **bat doi xung voi 2.18** (`CreateAsync` tra ve `[]` tai `:920`, `UpdateAsync` tra ve `entities` tai `:1166`).

---

## 3. Van de da biet

Cot "Trang thai" ghi ro van de con ton tai, da giai quyet mot phan hay da giai quyet hoan toan theo code hien tai. So dong la theo code hien tai; cac van de moi o cuoi bang (35-41).

| # | Van de | Vi tri | Anh huong | Trang thai |
|---|---|---|---|---|
| 1 | **Ten file `CoreSQLTenant.cs` gay hieu nham: khong co bat ky logic multi-tenant nao.** Grep chuoi `enant` tren toan file = 0 ket qua. Khong co tenant id, tenant column, tenant context, tenant filter | `CoreSQLTenant.cs` (toan file); class khai bao tai `CoreSQLTenant.cs:17` la `CoreSQL`, khong phai `CoreSQLTenant` | Developer/AI doc ten file se tuong lop nay cung cap tenant isolation va **bo qua viec tu loc theo tenant** -> ro ri du lieu giua cac don vi thue. Vai tro thuc te chi la mapping `TEntityFrom` -> `TEntityTo` | Con |
| 2 | XML doc cua cac ham `FindAll*` truoc day ghi "hoặc null nếu không tìm thấy kết quả" nhung than ham tra ve `[]` | Doc hien tai: `CoreSQLTenant.cs:497, 547, 593, 639` ghi "danh sách rỗng"; code: `:535, 582, 628, 671` | Doc va code **da khop**: luon la list rong, khong bao gio `null` | **Da giai quyet** |
| 3 | Bat doi xung gia tri tra ve khi input rong: `FindAllWithScriptAsync` tra ve `null`, con `FindAllAsync`/`FindAllSortDeletedAsync` tra ve `[]` | `CoreSQLTenant.cs:138` vs `:535, 582, 628, 671` | Caller de gap `NullReferenceException` khi dung chung mot cach xu ly ket qua cho ca hai nhom API | Con |
| 4 | Guard `if (entityConvert is null)` la **code khong bao gio chay**: `MapUsingExpression` luon tra ve instance moi qua `Expression.MemberInit(Expression.New(typeof(TTo)), ...)` | `CoreSQLTenant.cs:702, 760, 952, 1009`; nguon: `ProjectToExtensions.cs:183-187` | Tao cam giac an toan gia. Truong hop map that bai thuc su (thuoc tinh bi bo qua) **khong** bi guard nay phat hien -> ghi gia tri mac dinh vao DB | Con |
| 5 | `MapUsingExpression` chi bind khi ten trung **va** kieu trung **va** thuoc tinh nguon `CanWrite`; thuoc tinh khong thoa bi bo qua am tham. Ket hop full-row update gay **ghi de `null`/`0` len cot dang co du lieu** | Map: `ProjectToExtensions.cs:157-160`; update: `CoreSQLTenant.cs:970, 1024, 1093, 1159` (qua `CoreSQLWriteHelper.ApplyUpdate`/`ApplyUpdateRange`) | **Rui ro mat du lieu cao nhat cua module.** Bat ky sai khac ten/kieu giua `TEntityFrom` va `TEntityTo` deu dan den xoa du lieu cot tuong ung khi UPDATE. **Giam nhe**: cac cot `Created*` duoc giu nguyen (van de 29); cac cot khac van bi ghi de | **Giai quyet mot phan** (chi voi nhom `Created*`) |
| 6 | `MapUsingExpression` goi `.Compile()` moi lan, khong cache; trong cac overload nhan `IEnumerable` thi compile **cho tung phan tu** | `ProjectToExtensions.cs:185`; vong lap: `CoreSQLTenant.cs:818-819, 888-889, 1066-1067, 1135-1136` | Chi phi CPU va allocation tang tuyen tinh theo so phan tu; diem nghen hieu nang ro rang khi ghi lo lon | Con |
| 7 | `IsExecuteNonQueryAsync` **khong** duoc bao boc bang `_pipelineWrite` (khong retry, khong circuit breaker - **co chu dich**, de chay trong transaction cua caller) va **khong** goi `SaveChangesAsync` (khong dien cot audit, khong publish domain event). **`cancellationToken` gio da duoc truyen vao lenh SQL** (`CommandDefinition`) | `CoreSQLTenant.cs:245-254` | Mat co che resilience (co chu dich), mat viec tu dien cac cot `ModifiedUser`/`ModifiedDate`/..., mat publish domain event. Da **khac phuc**: mat kha nang huy tac vu. **Khong** mat "audit trail" vi module khong sinh audit trail o bat ky duong nao (xem van de 26) | **Giai quyet mot phan** (CT da truyen; Polly bo qua la co y) |
| 8 | Thu tu tham so trong XML doc cua `IsExecuteNonQueryAsync` khac thu tu trong signature | Doc: `CoreSQLTenant.cs:217-223`; signature: `:226-233` | Doc sai. Truyen tham so theo doc se sai vi tri; theo signature dung la `(scriptSQLQuery, context, transaction, parameters, ...)` | Con |
| 9 | Cac tham so `DBContextWrite context` va `DbConnection context` **khong duoc null-check** o bat ky overload nao | `CoreSQLTenant.cs:245, 775, 912, 1024, 1159` (cac overload Update NRE ben trong `CoreSQLWriteHelper.ApplyUpdate`, `CoreSQLWriteHelper.cs:38`) | `NullReferenceException` khong co thong tin ngu canh, khong ghi log, thay vi `ArgumentNullException` ro rang | Con |
| 10 | Raw SQL **khong duoc validate** ngoai kiem tra rong/trang; script duoc noi suy truc tiep vao chuoi SQL | `CoreSQLTenant.cs:82, 89-97, 134, 141-149, 184, 191-199, 237` | Neu caller ghep chuoi tu input nguoi dung -> **SQL injection**. Module khong co lop phong ve nao | Con |
| 11 | Hardcode `SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;` cho moi truy van `CommandType.Text`, khong the tat | `CoreSQLTenant.cs:92, 144, 194` | Dirty read tren toan bo duong doc raw SQL: co the doc du lieu chua commit, doc trung hoac bo sot dong. Khong phu hop cho nghiep vu tai chinh/doi soat | Con |
| 12 | Ten cot soft delete hardcode la chuoi `"IsDeleted"`, khong cau hinh duoc; `FindOneAsync`/`FindAllAsync` (khong co hau to `SortDeleted`) **khong loc** soft delete. `FindByIdAsync` **da** loai ban ghi xoa mem | Hang so: `CoreSQLTenant.cs:26` va `CoreSQLWriteHelper.cs:15`; su dung loc: `CoreSQLTenant.cs:330, 380, 516, 566`; `FindByIdAsync` loc qua `IsSoftDeleted` (`:291, 295`); khong loc: `FindOneAsync` (`:423, 469`), `FindAllAsync` (`:609, 655`) | Dat ten gan giong nhau (`FindOneAsync` vs `FindOneSortDeletedAsync`) rat de dung sai ham -> lo ban ghi da xoa mem ra ngoai. Neu `TEntityTo` khong co cot `IsDeleted`, nhom `SortDeleted` se nem `InvalidOperationException` (con `FindByIdAsync` thi bo qua, khong loi) | **Giai quyet mot phan** (`FindByIdAsync`) |
| 13 | **Khong co API Delete/Remove nao** trong ca class va interface | `CoreSQLTenant.cs` (khong ton tai); `ICoreSQL.cs` (21 thanh vien, khong co Delete) | Muon xoa (cung hoac mem) phai dung `UpdateAsync` (mang rui ro full-row update) hoac raw SQL qua `IsExecuteNonQueryAsync` (khong qua `OnBeforeSaveChanges` nen **khong dien cac cot audit tren ban ghi**, khong publish domain event - xem van de 7; day khong phai "mat audit trail" vi module khong sinh audit trail o bat ky duong nao, xem van de 26) | Con |
| 14 | **Khong ho tro phan trang va dem**; `ToListAsync` keo toan bo tap ket qua. **Sap xep da duoc ho tro** (`sorting`) | `CoreSQLTenant.cs:533, 578, 626, 667` (`ToListAsync`); sorting: `:340, 390, 433, 479, 526, 576, 619, 665` | Rui ro OOM va command timeout voi bang lon. Truoc day overload co `sorting` chi ton tai o lop 3 type parameter; nay lop 4 type parameter cung co | **Giai quyet mot phan** (sorting da co; phan trang/dem chua) |
| 15 | `ProjectTo` bat exception cho **tung thuoc tinh** va **tung phan tu**, chi ghi log ra Console roi bo qua | `ProjectToExtensions.cs:56-59, 111-123` | Mapping that bai am tham: field bi thieu gia tri, hoac phan tu bi loai khoi danh sach ket qua, ma **khong co exception va khong vao log he thong** (chi Console). Nhanh `selector` (khi truyen `selector` khac `null`) **khong** qua `ProjectTo` nen khong bi anh huong | Con (tru nhanh `selector`) |
| 16 | `_pipelineWrite` retry bao boc `SaveChangesAsync`; khong co idempotency key | `CoreSQLWriteHelper.cs:100-104`; goi tai `CoreSQLTenant.cs:723-725, 778-780, 848-850, 915-917, 972-974, 1026-1028, 1095-1097, 1161-1163`; chinh sach: `SqlResiliencePolicyFactory.cs:44-52, 210-228, 241-259` | Retry ghi **chi** voi `WriteSafeRetrySqlErrors = {233, 1205, 40613, 49918, 49919, 49920}`; **khong** retry `-1`, `64` (mat ket noi giua chung) va `SocketException` -> rui ro insert/update trung do commit roi mat ket noi **da loai bo**. Con lai: khong co idempotency key; do an toan cua cac ma loi trong `WriteSafeRetrySqlErrors` dua tren ghi chu cua code | **Giai quyet phan lon** |
| 17 | Cac overload nhan `context` co XML doc noi "theo cùng một transaction" nhung than ham goi `SaveChangesAsync` **ngay** | Doc: `CoreSQLTenant.cs:731, 856, 980, 1103`; code: `:778-780, 915-917, 1026-1028, 1161-1163` | Ham chi nam trong transaction chung **neu caller da tu mo transaction**. Lop nay khong mo transaction; hieu sai doc dan den ky vong nguyen tu khong duoc dam bao. Khi caller co transaction, `SaveAsync` **khong retry** (van de 39) | Con |
| 18 | Bat doi xung `Data` trong tuple khi that bai: `(0, null)`, `(0, entity)`, `(0, entities)`, hoac `(0, [])` tuy overload va tuy nhanh. Xung dot concurrency cung cho `Result = 0` (cung nhanh `(0, entity)`/`(0, [])`/`(0, entities)`) | `CoreSQLTenant.cs:751, 764, 782-783, 878, 907, 919-920, 1000, 1013, 1030-1031, 1125, 1154, 1165-1166` | Caller khong the dua vao `Data != null` de biet thanh cong; buoc phai kiem tra `Result`. `Data` la entity dau vao khi that bai de gay ngo nhan da ghi thanh cong | Con |
| 19 | Phan tu map that bai trong cac overload `IEnumerable` bi bo qua **khong ghi log** | `CoreSQLTenant.cs:821, 891, 1069, 1138` (nhanh `if (entityConvert is not null)` khong co `else`) | So ban ghi ghi duoc co the it hon so phan tu dau vao ma khong co canh bao nao | Con |
| 20 | Cac overload `IEnumerable` truoc day duyet `entities` **nhieu lan** (`IsNullOrEmpty()` roi `foreach`) | Nay materialize 1 lan o dau ham: `CoreSQLTenant.cs:802, 872, 1050, 1119` (`entities as IReadOnlyCollection<TEntityFrom> ?? entities?.ToList()`) | `IEnumerable` lazy chi duyet mot lan nay duoc `ToList()` truoc nen cho ket qua dung | **Da giai quyet** |
| 21 | Khong co `try/catch` o `CoreSQLTenant.cs`; `try/catch` duy nhat nam trong `CoreSQLWriteHelper.SaveAsync` va chi bat `DbUpdateConcurrencyException` | `CoreSQLTenant.cs` (toan file); `CoreSQLWriteHelper.cs:92-111` | Moi exception khac cua EF Core/Dapper/Polly nem thang len caller **khong duoc ghi log tai lop repository**; chi guard clause nghiep vu va xung dot concurrency duoc log qua `FailLogic` | **Thay doi** (xem van de 38 cho hanh vi concurrency moi) |
| 22 | Kiem tra danh sach rong khong nhat quan: `entitiesConvert.IsNullOrEmpty()` o 3 cho, nhung `entitiesConvert is null \|\| entitiesConvert.Count <= 0` o cho thu 4 | `CoreSQLTenant.cs:833, 903, 1081` vs `:1150` | Chi la khong nhat quan ve style, hanh vi tuong duong. Gay kho bao tri | Con |
| 23 | Lop nay `abstract` nhung trong repo **khong co lop con nao ke thua** (grep `: CoreSQL<` voi 4 type parameter khong co ket qua) | Toan repo | Khong co vi du su dung thuc te trong repo de doi chieu hanh vi; moi ket luan ve cach dung phai dua tren source cua chinh lop nay | Con |
| 24 | `FindByIdAsync` chi ho tro **khoa chinh don** (`keyValues: [id]`), tham so kieu `object` | `CoreSQLTenant.cs:265, 284` | Bang co khoa chinh phuc hop khong dung duoc ham nay. Sai kieu `id` chi phat hien tai runtime | Con |
| 25 | `FindOneWithScalarScriptAsync` chen `SET TRANSACTION ISOLATION LEVEL ...;` truoc script roi goi `ExecuteScalarAsync` | `CoreSQLTenant.cs:191-199, 201-211` | Voi script `Text` nhieu cau lenh, ket qua scalar phu thuoc statement nao tra ve tap ket qua dau tien. **Khong xac dinh duoc tu source code** hanh vi chinh xac cua SQL Server trong moi truong hop; can kiem chung thuc te | Con |
| 26 | **`AuditModel` KHONG sinh audit trail.** `DetectChangesAudit` co toan bo than ham thu thap thay doi bi comment (`#region NOT SUPPORT`) va **luon `return []`**; do do `DispatchAuditLog` luon thoat ngay. Khong co ban ghi audit log nao duoc tao boi bat ky API ghi nao cua lop | `WriteDbContext.cs:192-357` (`return []` tai `:356`), `:373-378` | Tham so `auditLog` cua 8 overload `CreateAsync`/`UpdateAsync` **chi co tac dung dien cac cot audit tren chinh ban ghi**, khong tao vet kiem toan. Bat ky ky vong "co audit trail day du" deu sai. Nhu vay dong "khong audit" cua `IsExecuteNonQueryAsync` (van de 7) **khong** la diem khac biet so voi cac API con lai | Con |
| 27 | **`ChangeTracker.Clear()` duoc goi tren `context` do caller truyen vao** sau moi `SaveChangesAsync` tra ve `> 0`; goi truoc ca khi kiem tra co domain event hay khong nen **luon chay** | `WriteDbContext.cs:433`; duong goi: `CoreSQLTenant.cs:778-780, 915-917, 1026-1028, 1161-1163` (qua `CoreSQLWriteHelper.SaveAsync`) -> `WriteDbContext.cs:88-91` -> `:366-370` | Side effect nang nhat len object dung chung: moi entity khac dang duoc `context` theo doi (da `Add`/`Attach`/vua doc len) bi detach, thay doi chua luu cua chung bi mat, cac `SaveChangesAsync` sau khong ghi gi. Pha vo pattern unit-of-work nhieu buoc tren cung mot `DBContextWrite` | Con |
| 28 | Lop nay chuyen tiep domain event khi `entityConvert is IAggregate`, nhung `DispatchDomainEvents` chi thu event tu `ChangeTracker.Entries<Aggregate>()` - **lop truu tuong `Aggregate`**, khong phai interface `IAggregate` | Chuyen tiep: `CoreSQLTenant.cs:710-713, 768-771, 824-827, 894-897, 960-963, 1017-1020, 1072-1075, 1141-1144`; thu event: `WriteDbContext.cs:421` | Neu `TEntityTo` implement `IAggregate` truc tiep ma khong ke thua `Aggregate` (`Abstractions/Aggregate.cs:12`), domain event duoc gan vao entity nhung **khong bao gio duoc publish** - mat su kien am tham, khong log, khong exception | Con |
| 29 | Nhom cot `Modified*` chi duoc dien khi `auditLog` khac `null`. Nhom cot `Created*` khong duoc dien lai o nhanh `Modified` **nhung nay duoc giu nguyen** boi `ApplyUpdate` | `WriteDbContext.cs:168-181`; giu `Created*`: `CoreSQLWriteHelper.cs:21-47` | `UpdateAsync(entity)` khong truyen `auditLog` van ghi de `ModifiedUser/ModifiedDate/...` bang gia tri cua `entityConvert` (thuong `null`). **Cac cot `Created*` (7 cot trong `CreationColumns`) khong con bi ghi de** neu `TEntityTo` co chung trong metadata EF (ten chinh xac). Cot `Created*` ten khac khong duoc bao ve | **Giai quyet mot phan** (`Created*` da giu; `Modified*` chua) |
| 30 | Khi INSERT, `OnBeforeSaveChanges` **cuong che** `IsDeleted = false` va **cuong che** `ModifiedDate/ModifiedUser/ModifiedUserCode/ModifiedUserOrganization` ve `null`, bo qua gia tri caller da dat | `WriteDbContext.cs:154, 161-164` | Khong the tao ban ghi o trang thai da xoa mem, va khong the ghi san thong tin sua khi tao. Chi ap dung voi entity implement `IBaseEntitySQL` (`WriteDbContext.cs:132`); entity khong implement interface nay **khong duoc dien cot audit nao** | Con |
| 31 | `ProjectTo` yeu cau kieu dich co constructor cong khai khong tham so, va **hai overload xu ly loi khac nhau**: overload doi tuong don goi `Activator.CreateInstance` **ngoai** `try/catch` -> nem `MissingMethodException` ra caller; overload `List<T>` goi **trong** `try/catch` -> bo qua tung phan tu va tra ve `[]` | `ProjectToExtensions.cs:29` vs `:92` (trong `try` tai `:90-123`) | Cung mot loi cau hinh kieu cho ket qua hoan toan khac nhau: `FindOneAsync<TDto>` (khi `selector = null`) nem exception, con `FindAllAsync<TDto>` (khi `selector = null`) tra ve list rong nhu the "khong co du lieu" | Con |
| 32 | Guard clause duoc ghi log qua `FailLogic` o muc **`LogLevel.Information`**, khong phai `Warning`/`Error` | `LoggerExtensions.cs:179-182, 358` | Cac truong hop "am tham tra ve `0`/`null`/`false`" (script rong, `entity` null, `entities` rong) **va xung dot concurrency (van de 38)** se **khong xuat hien** trong log neu minimum level cua he thong tu `Warning` tro len -> loi nghiep vu bien mat hoan toan | Con |
| 33 | Dead code: bien `result` duoc khoi tao `0` roi bi ghi de ngay o cau lenh ke tiep, khong nhanh nao doc gia tri `0` ban dau; mot cho dung `var` thay vi `int` | `CoreSQLTenant.cs:718, 773, 840, 910, 1022, 1091, 1157`; rieng `:965` dung `var result = 0;` thay vi `int` | Khong anh huong hanh vi, chi gay nhieu khi doc code va khong nhat quan style | Con |
| 34 | `MapUsingExpression` doi hoi **thuoc tinh nguon phai `CanWrite`** moi map (`sourceProp.CanWrite is false` -> bo qua), trong khi de **doc** gia tri chi can `CanRead` | `ProjectToExtensions.cs:157-163` | Moi thuoc tinh chi doc (computed property, `{ get; }`, `=> expression`) cua `TEntityFrom` bi bo qua khi ghi -> cot tuong ung nhan gia tri mac dinh va (voi full-row update) ghi de len DB. Day la mot **loi trong source code**, khong phai gioi han co y | Con |
| 35 | **Thay doi chu ky pha vo tuong thich nguon**: cac ham `Find*` them `selector` va `sorting` **truoc** `cancellationToken`. Caller truyen `cancellationToken` theo **vi tri** (vi du `FindOneAsync<TDto>(filters, ct)`, `FindAllSortDeletedAsync(filters, isDeleted, ct)`) khong con bien dich (vi tri do gio la `selector`/`sorting`) | Chu ky: `CoreSQLTenant.cs:313-318, 363-367, 409-413, 455-458, 499-504, 549-553, 595-599, 641-644`; `ICoreSQL.cs` (dong khai bao ham: 106, 122, 138, 152, 168, 184, 200, 214) | Loi bien dich (khong am tham) o caller cu; can doi sang truyen ten `cancellationToken: ct`. Caller chi truyen `filters` (va `isDeleted`) khong bi anh huong | Moi |
| 36 | `TranslateSelector` dich `selector` bang `WhereReplacerVisitor`: `VisitLambda` thay tham so cua **moi** lambda bang cung mot tham so `TEntityTo` (khong ho tro lambda long nhau), `VisitMember` chi thay thanh vien truy cap **truc tiep tren tham so** va dung `Expression.PropertyOrField` (nem `ArgumentException` neu `TEntityTo` khong co thuoc tinh **cung ten**); lop **khong override `VisitParameter`** | `CoreSQLTenant.cs:1175-1176`; `ProjectToExtensions.cs:404-425` | Selector viet tren `TEntityFrom` phu thuoc vao viec `TEntityTo` co cung ten thuoc tinh. Selector co lambda long nhau (vi du `Select(i => ...)` ben trong) hoac dung tham so truc tiep co the loi hoac cho ket qua sai; hanh vi chinh xac cua cac truong hop sau **chua kiem chung duoc tu source code** | Moi |
| 37 | `sorting` **bo qua am tham** ten thuoc tinh khong hop le: ten so khop khong phan biet hoa thuong voi `entityType.GetProperties()` cua `TEntityTo`; ten khong khop (hoac `entityType` la `null`) -> tieu chi bi bo qua, khong log, khong loi. Chi sap xep duoc thuoc tinh scalar duoc map trong EF | `SortOption.cs:98-144`; goi tai `CoreSQLTenant.cs:340, 390, 433, 479, 526, 576, 619, 665` | An toan voi du lieu client (khong loi, khong injection do dung `EF.Property`) nhung **khong bao loi khi sai ten**: `FindOne*` co the tra ban ghi khac ky vong. `SortBuilder.Asc`/`Desc` voi lambda khong dang `x => x.Property` nem `ArgumentException` (`SortOption.cs:36-49`) | Moi |
| 38 | `DbUpdateConcurrencyException` bi nuot thanh `0` boi `CoreSQLWriteHelper.SaveAsync`: ghi log `FailLogic` (muc Information, van de 32) roi tra `0`. Trong cac overload tra tuple, ket qua la `(0, entity)`/`(0, [])`/`(0, entities)` | `CoreSQLWriteHelper.cs:106-111` | Caller khong con exception de phan biet "khong tim thay dong de update" / "RowVersion lech" voi cac truong hop `Result = 0` khac (guard, 0 dong). Trong transaction cua caller, `Result = 0` khong tu rollback - caller phai tu kiem tra `Result` | Moi |
| 39 | Khi `context.Database.CurrentTransaction != null`, `SaveAsync` **bo qua ca `_pipelineWrite`** - khong chi retry ma ca circuit breaker - va goi `SaveChangesAsync` truc tiep. Chi nhan biet transaction do EF quan ly (`Database.CurrentTransaction`); code khong xu ly rieng `TransactionScope` | `CoreSQLWriteHelper.cs:94-98` | Co chu dich (comment: loi vd. deadlock da rollback ca transaction, chay lai rieng cau lenh se sai ngu canh) nhung dong nghia luong ghi trong transaction cua caller khong duoc bao ve boi circuit breaker. Hanh vi voi transaction ambient (`TransactionScope`) **khong xac dinh duoc tu source code** cua lop nay | Moi |
| 40 | `IsExecuteNonQueryAsync` tra `true` khi `rowsAffected != 0`: proc/batch co `SET NOCOUNT ON` (Dapper tra `-1`) va ca lenh DDL deu la `true`, ke ca khi thuc te 0 dong bi anh huong | `CoreSQLTenant.cs:244-254` | Khong the phan biet "chay nhung 0 dong" voi "chay thanh cong" trong proc `SET NOCOUNT ON`. Doi lai, loi bao `false` sai truoc day (proc NOCOUNT) da duoc khac phuc | Moi (danh doi co y) |
| 41 | `FindByIdAsync` tra `null` ca khi khong ton tai lan khi da xoa mem, va **khong co cach** lay ban ghi xoa mem qua ham nay. Hanh vi doi so voi ban truoc (truoc day tra ca ban ghi xoa mem) | `CoreSQLTenant.cs:291, 295`; `CoreSQLWriteHelper.cs:65-71` | Caller cu dua vao viec `FindByIdAsync` tra ban ghi xoa mem (vi du de khoi phuc) se nhan `null`. Phai dung `FindOneAsync` (khong loc `IsDeleted`) hoac `FindOneSortDeletedAsync(isDeleted: true)` | Moi |
