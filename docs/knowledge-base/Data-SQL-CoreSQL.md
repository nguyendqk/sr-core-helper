# CoreSQL&lt;TEntity, DBContextRead, DBContextWrite&gt; / ICoreSQL&lt;TEntity, DBContextRead, DBContextWrite&gt;

> Nguon: `FTELSRCore.Shared/Data/SQL/Core/CoreSQL.cs`, `FTELSRCore.Shared/Data/SQL/Core/ICoreSQL.cs`
> Loai: `CoreSQL<TEntity, DBContextRead, DBContextWrite>` la **abstract partial class**; `ICoreSQL<TEntity, DBContextRead, DBContextWrite>` la **interface**
> Cap nhat theo code hien tai (chua commit)

> [!NOTE]
> **Cap nhat gan day.** Tai lieu da duoc doi chieu lai voi `CoreSQL.cs`, `ICoreSQL.cs`, `SortOption.cs`, `CoreSQLWriteHelper.cs` va `SqlResiliencePolicyFactory.cs`. Cac thay doi chinh:
> - `IsExecuteNonQueryAsync`: tra `true` khi `rowsAffected != 0` (truoc la `> 0`, proc co `SET NOCOUNT ON` tra `-1` khong con bi bao `false`); `cancellationToken` **da duoc truyen** xuong Dapper qua `CommandDefinition`; van **khong** qua Polly (co chu dich).
> - `FindByIdAsync`: tra `null` neu ban ghi xoa mem (`IsDeleted = true`); entity khong co cot `IsDeleted` thi bo qua, khong loi.
> - Cac ham `IEnumerable<TEntity>` (`CreateAsync`/`UpdateAsync`, 4 overload): materialize 1 lan o dau ham; `Data` tra ve la list da materialize.
> - Moi lenh ghi (8 cho) di qua `CoreSQLWriteHelper.SaveAsync`: trong transaction cua caller (`Database.CurrentTransaction != null`) **khong retry**; `DbUpdateConcurrencyException` duoc bat, log `FailLogic` va tra `0`.
> - `UpdateAsync` (4 overload) dung `CoreSQLWriteHelper.ApplyUpdate`/`ApplyUpdateRange`: danh dau `Modified` toan bo nhung **giu nguyen** cac cot `Created*`.
> - Cac `Find*` EF (ca ban `TDto` va ban `TEntity`) co them `sorting: Func<SortBuilder<TEntity>, SortBuilder<TEntity>>` (truoc `cancellationToken`); cac ban `TDto` co them `selector` chieu server-side (truoc `sorting`). Ap dung ca trong `ICoreSQL`. Kieu moi `SortOption`/`SortBuilder<T>`.
> - Resilience luong ghi: retry ghi chi voi `WriteSafeRetrySqlErrors` = {233, 1205, 40613, 49918, 49919, 49920}; khong con retry `-1`, `64`, `SocketException`.
>
> **Luu y:** so dong tham chieu (`CoreSQL.cs:NNN`) o cac cho **khong duoc cap nhat** co the bi lech so voi code hien tai; hay **tim theo ten ham**. Cac so dong trong muc 1, 2.4 den 2.22 va muc 3 da duoc doi chieu lai voi code hien tai; muc 2.1 den 2.3 (ham raw SQL doc, khong doi dong). So dong tham chieu sang file khac (`WriteDbContext.cs`, `ProjectToExtensions.cs`, `UnitOfWork.cs`, `DapperSQLDBContext.cs`...) **khong** duoc doi chieu lai trong lan cap nhat nay.

> [!IMPORTANT]
> **Phan biet danh tinh type.** File `CoreSQL.cs:16` khai bao `public abstract partial class CoreSQL<TEntity, DBContextRead, DBContextWrite>` (**3 type parameter**). File `CoreSQLTenant.cs:17` khai bao `public abstract partial class CoreSQL<TEntityFrom, TEntityTo, DBContextRead, DBContextWrite>` (**4 type parameter**). Vi khac arity nen day la **hai generic type doc lap**, khong phai hai phan partial cua cung mot class. Tai lieu nay chi mo ta type **3 type parameter**.

## 1. Tong quan

`CoreSQL<TEntity, DBContextRead, DBContextWrite>` la lop co so truu tuong (base repository) cua tang truy cap du lieu SQL Server trong thu vien `FTELSRCore.Shared`. Lop nay gom hai kenh truy cap vao mot API duy nhat: **EF Core** (qua `IDbContextFactory<DBContextRead>` cho doc va `IDbContextFactory<DBContextWrite>` cho ghi) va **raw SQL/Dapper** (qua `IDapperSQLDBContext`). Moi lenh EF Core va moi lenh Dapper doc deu duoc boc trong Polly `ResiliencePipeline` (`_pipelineRead` / `_pipelineWrite`) duoc inject tu ngoai (`CoreSQL.cs:23`, `CoreSQL.cs:25`).

Lop nam o tang Data Access, duoc cac repository nghiep vu cua tung microservice ke thua (constructor la `protected` — `CoreSQL.cs:35`). Trong repo `sr-core-helper` khong co class nao ke thua `CoreSQL<,,>` va cung khong co doan code nao dang ky DI cho no; day la thu vien duoc build ra DLL roi copy sang cac repo API khac (xem `Target Name="CopyToOtherLibs"` trong `FTELSRCore.Shared/FTELSRCore.Shared.csproj`).

### 1.1 Pham vi chuc nang

| Lam duoc | Khong lam duoc |
|---|---|
| Doc 1 ban ghi theo khoa chinh bang EF Core `FindAsync` (`CoreSQL.cs:273-274`); ban ghi xoa mem (`IsDeleted = true`) coi nhu khong ton tai -> tra `null` (`CoreSQL.cs:282-286`) | **Khong co bat ky API xoa nao** (khong `Delete`, `Remove`, `RemoveRange`, `ExecuteDelete`) — ca hard delete lan soft delete deu khong duoc cung cap |
| Doc 1 / nhieu ban ghi theo mang `Expression<Func<TEntity, bool>>[]` filter, to hop bang `Aggregate` + `Where` (AND logic) | Khong ho tro OR giua cac filter (moi phan tu trong `filters` duoc noi bang `Where` lien tiep -> luon la AND) |
| Loc theo cot soft delete bang `EF.Property<bool>(x, "IsDeleted")` trong nhom `*SortDeletedAsync` | Khong doc duoc entity ma **model EF Core** khong khai bao property `IsDeleted` kieu `bool` (CLR property hoac shadow property deu duoc `EF.Property` chap nhan) bang nhom `*SortDeletedAsync` — ten cot hardcode tai `CoreSQL.cs:27` |
| Anh xa entity -> DTO bang reflection qua `ProjectTo<TEntity, TDto>()` | Chieu server-side xuong SQL bang `selector` (`Select(selector)`) o cac ban `<TDto>` cua `FindOne*`/`FindAll*`; khi `selector` la `null` thi lay entity roi map bang reflection qua `ProjectTo<TEntity, TDto>()` | Khong co AutoMapper mac dinh; `ProjectTo` chi map property **cung ten**, reflection, khong cache |
| Sap xep (`sorting`) cho **moi** `Find*` nhom EF (`FindOne*`, `FindAll*`, ca ban `TDto` va `TEntity`) qua `Func<SortBuilder<TEntity>, SortBuilder<TEntity>>`, vi du `s => s.Desc(x => x.CreatedDate).Asc(x => x.Id)` hoac `s => s.Parse("createdDate desc, id")`; ten thuoc tinh duoc kiem tra theo metadata EF, ten khong hop le bi bo qua | Khong ap dung `sorting` cho `FindOneWithScript*`/`FindAllWithScriptAsync`/`FindByIdAsync`. Sorting chi nhan thuoc tinh scalar duoc map trong EF (khong bieu thuc tinh toan, khong thuoc tinh long nhau — dung overload cu 2.7 cho truong hop do). Khong co phan trang (`Skip`/`Take`), khong co `Count`/`Any`/`Exists`, khong co `Include`/eager loading, khong co `GroupBy` |
| Thuc thi raw SQL / stored procedure doc: 1 dong, nhieu dong, 1 gia tri scalar | Khong co API raw SQL doc nao nhan `DbConnection`/`DbTransaction` cua caller (chi `IsExecuteNonQueryAsync` nhan) |
| Thuc thi raw SQL non-query tren `DbConnection` + `DbTransaction` do caller cung cap (`IsExecuteNonQueryAsync`) | `IsExecuteNonQueryAsync` **khong** duoc boc Polly pipeline (co chu dich: chay trong transaction cua caller). `CancellationToken` **co** duoc truyen xuong Dapper qua `CommandDefinition` (`CoreSQL.cs:236-243`); tra `true` khi `rowsAffected != 0` |
| Them / cap nhat 1 entity hoac 1 tap entity, kem `AuditModel` tuy chon — `AuditModel` chi duoc dung de gan cac field `Created*`/`Modified*` tren entity implement `IBaseEntitySQL` | Khong co upsert, khong co bulk update kieu `ExecuteUpdate`, khong co tracking-free update theo dieu kien. `UpdateAsync` luon **giu nguyen** cac cot `Created*` (khong cho ghi de chung — xem 2.19). **Khong ghi audit log**: `WriteDbContext.DetectChangesAudit` luon tra `[]` (`WriteDbContext.cs:356`) — xem muc 3 #28. **Khong giu duoc change tracking** cua `DBContextWrite` do caller truyen vao: sau moi lan luu thanh cong `WriteDbContext` goi `ChangeTracker.Clear()` (`WriteDbContext.cs:433`) — xem muc 3 #27 |
| Ap Polly retry + circuit breaker cho toan bo lenh EF Core va Dapper doc; cho lenh ghi EF Core ap `_pipelineWrite` quanh `SaveChangesAsync` (qua `CoreSQLWriteHelper.SaveAsync`) khi context **khong** nam trong transaction cua caller | `IsExecuteNonQueryAsync` khong co resilience; cac lenh `AddAsync`/`AddRangeAsync`/`ApplyUpdate`/`ApplyUpdateRange` nam ngoai pipeline (chi `SaveChangesAsync` nam trong); khi `context.Database.CurrentTransaction != null` thi **khong retry** (goi `SaveChangesAsync` truc tiep); retry ghi chi cho `WriteSafeRetrySqlErrors` (khong retry `-1`, `64`, timeout) |
| Ghi log nghiep vu khi guard clause chan dau vao (`_logger.FailLogic`, `LogLevel.Information` — `LoggerExtensions.cs:179-182`) | **`CoreSQL.cs` khong chua `catch` nao**; ngoai le duy nhat nam o `CoreSQLWriteHelper.SaveAsync`: bat `DbUpdateConcurrencyException`, ghi log `FailLogic` va tra `0` (`CoreSQLWriteHelper.cs:106-111`). Moi exception khac deu noi len caller va khong duoc log. Nhom `FindOne*`/`FindAll*` EF Core **khong** co guard clause nao nen cung khong ghi log |

### 1.2 Dependency

| Thanh phan | Muc dich su dung |
|---|---|
| `ILogger<CoreSQL<TEntity, DBContextRead, DBContextWrite>>` (`CoreSQL.cs:21`) | Chi dung de goi `_logger.FailLogic(...)` trong cac guard clause. Extension dinh nghia tai `FTELSRCore.Shared/Extensions/Loggers/LoggerExtensions.cs:358`, gan `EventId` = 107 va category `BIZ_LOGIC` |
| `Polly.ResiliencePipeline _pipelineRead` (`CoreSQL.cs:23`) | Boc moi lenh doc (EF Core + Dapper). Duoc inject qua constructor, **khong** duoc tao ben trong class |
| `Polly.ResiliencePipeline _pipelineWrite` (`CoreSQL.cs:25`) | Duoc **truyen vao** `CoreSQLWriteHelper.SaveAsync` (8 cho trong `CoreSQL.cs`: `:717-719`, `:752-754`, `:791-793`, `:829-831`, `:867-869`, `:902-904`, `:940-942`, `:977-979`); helper boc rieng loi goi `SaveChangesAsync` bang pipeline nay, tru khi context dang trong transaction cua caller (`CoreSQLWriteHelper.cs:94-104`). `CoreSQL.cs` khong con goi `_pipelineWrite.ExecuteAsync` truc tiep |
| `CoreSQLWriteHelper` (`Data/SQL/Core/CoreSQLWriteHelper.cs`, `internal static class`) | Ham dung chung cho luong ghi (chia se voi `CoreSQL<TEntityFrom, TEntityTo, ...>`): `ApplyUpdate`/`ApplyUpdateRange` (giu nguyen cot `Created*`), `IsSoftDeleted` (dung o `FindByIdAsync`), `SaveAsync` (xu ly transaction cua caller + `DbUpdateConcurrencyException`). Chi tiet o 1.4 |
| `SortOption`/`SortBuilder<T>` (`Data/SQL/Core/SortOption.cs`) | Kieu mo ta tieu chi sap xep cho tham so `sorting` cua cac `Find*`; `SortOptionExtensions.ApplySorting` (internal) ap sap xep len `IQueryable` theo metadata EF. Chi tiet o 1.4 |
| `Lazy<IDapperSQLDBContext> _dapperDbContext` (`CoreSQL.cs:29`) | Thuc thi raw SQL doc: `GetOne`, `GetAll`, `GetOneExecute`. Implementation `DapperSQLDBContext` khoi tao **mot `SqlConnection` moi cho moi lenh goi** (`Dapper/DapperSQLDBContext.cs:77-78`); `ConfigurationHelpers.CreateConnection` chi `new SqlConnection(...)` va **khong tu mo** (`Dapper/Helpers/ConfigurationHelpers.cs:16-19`) — Dapper mo khi thuc thi, `await using` dispose ngay sau. Hai method `ExecuteNonQueryAsync` va `GetAllExecuteAsync` cua interface **khong duoc `CoreSQL` dung** (xem muc 3 #30) |
| `Lazy<IDbContextFactory<DBContextRead>> _dbContextRead` (`CoreSQL.cs:31`) | Tao `DBContextRead` cho moi lenh doc EF Core; context duoc `await using` nen dispose ngay sau lenh |
| `Lazy<IDbContextFactory<DBContextWrite>> _dbContextWrite` (`CoreSQL.cs:33`) | Tao `DBContextWrite` cho cac overload ghi **khong** nhan `context` tu ngoai |
| `ReadDbContext<DBContextRead>` (`DbContexts/Read/ReadDbContext.cs:12`) | Rang buoc generic cho `DBContextRead`. La `DbContext` thuan, khong audit, khong domain event |
| `WriteDbContext<DBContextWrite>` (`DbContexts/Write/WriteDbContext.cs:16`) | Rang buoc generic cho `DBContextWrite`. Cung cap `SaveChangesAsync(AuditModel audit, bool acceptAllChangesOnSuccess, CancellationToken)` (`WriteDbContext.cs:75`) — goi `OnBeforeSaveChanges(audit)`, `DetectChangesAudit(audit)` (chi khi `audit is not null`) va `OnAfterSaveChanges(...)` khi `result > 0`. **Ba gioi han quan trong doc duoc tu source:** (1) `DetectChangesAudit` **luon `return []`** — toan bo than ham thu thap audit bi comment trong region `NOT SUPPORT` (`WriteDbContext.cs:356`), nen `DispatchAuditLog` luon thoat ngay o guard rong (`WriteDbContext.cs:375-378`) -> **khong co ban ghi audit log nao duoc tao**; (2) `OnAfterSaveChanges` -> `DispatchDomainEvents` goi **`ChangeTracker.Clear()` vo dieu kien** (`WriteDbContext.cs:433`); (3) `OnBeforeSaveChanges` chi xu ly entry co `Entity is IBaseEntitySQL` (`WriteDbContext.cs:131-132`) |
| `AuditModel` (`Models/Audits/AuditModel.cs:3`) | Record chua `Ip`, `Device`, `Method`, `Address`, `CreatorInfo`. Truyen xuyen suot xuong `WriteDbContext.SaveChangesAsync` |
| `ProjectToExtensions.ProjectTo<TEntity, TDto>` (`Extensions/ProjectToExtensions.cs:27` va `:76`) | Anh xa entity -> DTO bang reflection: `Activator.CreateInstance(typeof(TDto))` + copy property cung ten, bo qua property khi `dtoProp is null`, `dtoProp.CanWrite is false`, hoac **mot trong hai phia** (entity/DTO) co `NoMapAttribute` (`ProjectToExtensions.cs:47-52`). Hai overload **khong** hanh xu giong nhau khi khoi tao `TDto` that bai — xem 2.11 |
| `CollectionHelpers.IsNullOrEmpty<T>` (`Helpers/CollectionHelpers.cs:14`) | Guard clause cho cac overload nhan `IEnumerable<TEntity>` va kiem tra ket qua rong cua cac `FindAll*` |
| `Dapper` (`DynamicParameters`, `SqlMapper.ExecuteAsync`) | `DynamicParameters` la kieu tham so cua tat ca method raw SQL; `using static Dapper.SqlMapper;` (`CoreSQL.cs:10`) dua extension `ExecuteAsync` vao scope cho `IsExecuteNonQueryAsync` |
| `Microsoft.EntityFrameworkCore` (`EF.Property`, `EntityState`, `AsNoTracking`, `FirstOrDefaultAsync`, `ToListAsync`) | Xay query LINQ tren `DbSet<TEntity>` |
| `SqlResiliencePolicyFactory` (`Data/SQL/Helpers/Policies/SqlResiliencePolicyFactory.cs`) | **Khong duoc `CoreSQL.cs` tham chieu truc tiep.** La factory cau hinh pipeline (read: retry 3 lan exponential+jitter, CB 60%/5req/10s -> break 20s; write: retry toi da 1 lan **chi** voi `WriteSafeRetrySqlErrors` = {233, 1205, 40613, 49918, 49919, 49920} — nhung loi chac chan chua thuc thi hoac da bi rollback (`SqlResiliencePolicyFactory.cs:44-52`); **khong** retry `-1`, `64` (mat ket noi giua chung, khong biet da commit chua -> co the ghi trung), `-2` (timeout), `SocketException` va exception khong boc duoc `SqlException` o luong ghi (`:241-259`); CB 50%/10req/15s -> break 60s, CB van dung `ConnectionLevelSqlErrors` gom ca `-1`, `64` (`:58-67`)). Viec gan factory nay vao `_pipelineRead`/`_pipelineWrite` phai do code dang ky DI ben ngoai repo thuc hien — trong repo nay **khong co doan code nao goi `ConfigureReadPolicy`/`ConfigureWritePolicy`** |

> [!NOTE]
> **Polly co duoc ap dung o day khong?** Co — khac voi viec chi ton tai factory. `CoreSQL.cs` goi `_pipelineRead.ExecuteAsync(...)` tai 13 vi tri; luong ghi truyen `_pipelineWrite` vao `CoreSQLWriteHelper.SaveAsync` tai 8 vi tri (helper moi la noi goi `pipeline.ExecuteAsync`, `CoreSQLWriteHelper.cs:100-104`, va bo qua pipeline khi context dang trong transaction cua caller). `IsExecuteNonQueryAsync` (`CoreSQL.cs:217`) la ngoai le: no goi Dapper truc tiep, khong qua pipeline nao (co chu dich) — nhung **co** truyen `CancellationToken`.

### 1.3 Danh muc API

| API | Nhom | Mo ta ngan |
|---|---|---|
| `FindOneWithScriptAsync<TDto>` | Raw SQL / Dapper (doc) | Chay script SQL, tra 1 dong dau tien map sang `TDto` |
| `FindAllWithScriptAsync<TDto>` | Raw SQL / Dapper (doc) | Chay script SQL, tra danh sach `TDto` |
| `FindOneWithScalarScriptAsync<TDto>` | Raw SQL / Dapper (doc) | Chay script SQL, tra 1 gia tri scalar `TDto` |
| `IsExecuteNonQueryAsync` | Raw SQL / Dapper (ghi) | Chay script SQL non-query tren `DbConnection`/`DbTransaction` cua caller, tra `bool` |
| `FindByIdAsync` | EF Core doc (`DBContextRead`) | Tim entity theo khoa chinh, detach khoi change tracker; tra `null` neu ban ghi xoa mem |
| `FindOneSortDeletedAsync<TDto>(filters, isDeleted, selector, sorting, ct)` | EF Core doc (`DBContextRead`) | 1 entity theo filter + `IsDeleted` (+ sap xep), tra DTO: `selector` server-side hoac `ProjectTo` reflection |
| `FindOneSortDeletedAsync<TDto>(filters, Func<IQueryable,IOrderedQueryable> sorting, isDeleted, selector, ct)` | EF Core doc (`DBContextRead`) | Overload cu **khong** thuoc `ICoreSQL`: `sorting` la delegate LINQ tren `IQueryable` (sap xep tuy y), thu tu tham so khac 2.6 |
| `FindOneSortDeletedAsync(filters, isDeleted, sorting, ct)` | EF Core doc (`DBContextRead`) | 1 entity theo filter + `IsDeleted` (+ sap xep), tra `TEntity` |
| `FindOneAsync<TDto>(filters, selector, sorting, ct)` | EF Core doc (`DBContextRead`) | 1 entity theo filter (khong xet `IsDeleted`), co the sap xep, tra DTO |
| `FindOneAsync(filters, sorting, ct)` | EF Core doc (`DBContextRead`) | 1 entity theo filter (khong xet `IsDeleted`), co the sap xep, tra `TEntity` |
| `FindAllSortDeletedAsync<TDto>(filters, isDeleted, selector, sorting, ct)` | EF Core doc (`DBContextRead`) | Danh sach DTO theo filter + `IsDeleted` (+ sap xep) |
| `FindAllSortDeletedAsync(filters, isDeleted, sorting, ct)` | EF Core doc (`DBContextRead`) | Danh sach `TEntity` theo filter + `IsDeleted` (+ sap xep) |
| `FindAllAsync<TDto>(filters, selector, sorting, ct)` | EF Core doc (`DBContextRead`) | Danh sach DTO theo filter (khong xet `IsDeleted`), co the sap xep |
| `FindAllAsync(filters, sorting, ct)` | EF Core doc (`DBContextRead`) | Danh sach `TEntity` theo filter (khong xet `IsDeleted`), co the sap xep |
| `CreateAsync(TEntity, AuditModel, ct)` | EF Core ghi (`DBContextWrite` tu tao) | Them 1 entity, tu tao & dispose context, tra `int` |
| `CreateAsync(TEntity, DBContextWrite, AuditModel, ct)` | EF Core ghi (context cua caller) | Them 1 entity vao context cua caller, tra `(int Result, TEntity Data)` |
| `CreateAsync(IEnumerable<TEntity>, AuditModel, ct)` | EF Core ghi (`DBContextWrite` tu tao) | Them nhieu entity, tra `int` |
| `CreateAsync(IEnumerable<TEntity>, DBContextWrite, AuditModel, ct)` | EF Core ghi (context cua caller) | Them nhieu entity, tra `(int Result, IEnumerable<TEntity> Data)` |
| `UpdateAsync(TEntity, AuditModel, ct)` | EF Core ghi (`DBContextWrite` tu tao) | Cap nhat 1 entity, tra `int` |
| `UpdateAsync(TEntity, DBContextWrite, AuditModel, ct)` | EF Core ghi (context cua caller) | Cap nhat 1 entity, tra `(int Result, TEntity Data)` |
| `UpdateAsync(IEnumerable<TEntity>, AuditModel, ct)` | EF Core ghi (`DBContextWrite` tu tao) | Cap nhat nhieu entity, tra `int` |
| `UpdateAsync(IEnumerable<TEntity>, DBContextWrite, AuditModel, ct)` | EF Core ghi (context cua caller) | Cap nhat nhieu entity, tra `(int Result, IEnumerable<TEntity> Data)` |

Tong: **22 public method** tren class. `ICoreSQL` khai bao **21** trong so do — overload cu `FindOneSortDeletedAsync<TDto>(filters, Func<IQueryable,IOrderedQueryable> sorting, isDeleted, selector, ct)` chi ton tai tren class (`CoreSQL.cs:351`), ly do duoc ghi ngay trong XML doc tai `CoreSQL.cs:340-342`: `sorting` la delegate da bien dich (khong phai expression tree) nen khong the "dich" tham so kieu nhu `ReplaceParameters<TFrom,TTo>` de tai su dung cho lop `CoreSQL<TEntityFrom, TEntityTo, ...>`. Cac `Find*` con lai da co `sorting` kieu `SortBuilder` nen co mat trong `ICoreSQL`.

Thu tu tham so chung cua cac `Find*` EF: `filters`, [`isDeleted`], [`selector` — chi ban `<TDto>`], `sorting`, `cancellationToken` (`selector` va `sorting` dat **truoc** `cancellationToken`, xem muc 3 #36).

### 1.4 Khai bao type va constructor

**Signature type**

```csharp
public abstract partial class CoreSQL<TEntity, DBContextRead, DBContextWrite> : ICoreSQL<TEntity, DBContextRead, DBContextWrite>
    where TEntity : class
    where DBContextRead : ReadDbContext<DBContextRead>
    where DBContextWrite : WriteDbContext<DBContextWrite>
```

**Signature constructor** (`CoreSQL.cs:35-40`)

```csharp
protected CoreSQL(
    ILogger<CoreSQL<TEntity, DBContextRead, DBContextWrite>> logger,
    Lazy<IDapperSQLDBContext> dapperDbContext,
    Lazy<IDbContextFactory<DBContextRead>> contextRead,
    Lazy<IDbContextFactory<DBContextWrite>> contextWrite,
    ResiliencePipeline pipelineRead, ResiliencePipeline pipelineWrite)
```

**Field & const**

| Thanh vien | Kieu | Ghi chu |
|---|---|---|
| `_logger` | `ILogger<CoreSQL<TEntity, DBContextRead, DBContextWrite>>` | `private readonly` (`CoreSQL.cs:21`) |
| `_pipelineRead` | `ResiliencePipeline` | `private readonly` (`CoreSQL.cs:23`) |
| `_pipelineWrite` | `ResiliencePipeline` | `private readonly` (`CoreSQL.cs:25`) |
| `IsDeleted` | `const string` = `"IsDeleted"` | `private const` (`CoreSQL.cs:27`) — ten property soft delete, **hardcode** |
| `_dapperDbContext` | `Lazy<IDapperSQLDBContext>` | `private readonly` (`CoreSQL.cs:29`) |
| `_dbContextRead` | `Lazy<IDbContextFactory<DBContextRead>>` | `private readonly` (`CoreSQL.cs:31`) |
| `_dbContextWrite` | `Lazy<IDbContextFactory<DBContextWrite>>` | `private readonly` (`CoreSQL.cs:33`) |

> [!WARNING]
> Constructor **khong kiem tra null** cho bat ky tham so nao (`CoreSQL.cs:42-52` chi gan truc tiep). Neu DI truyen `null` cho `pipelineRead`/`pipelineWrite`, loi `NullReferenceException` se chi xuat hien tai lan goi method dau tien, khong phai tai thoi diem khoi tao. Tat ca field deu `private` nen **lop con khong truy cap duoc** `_logger`, `_dapperDbContext`, `_dbContextRead`, `_dbContextWrite`, `_pipelineRead`, `_pipelineWrite` — lop con chi co the `override` cac method `virtual`.

**Kieu `SortOption` / `SortBuilder<T>`** (`FTELSRCore.Shared/Data/SQL/Core/SortOption.cs`)

`sorting` la **delegate nhan `SortBuilder<TEntity>`** (khong phai `Func<IQueryable,...>`), vi du `s => s.Desc(x => x.CreatedDate).Asc(x => x.Id)`.

| Thanh vien | Mo ta |
|---|---|
| `SortBuilder<T>.Asc(Expression<Func<T, object>>)` / `Desc(...)` | Them tieu chi tang/giam dan tu lambda dang `x => x.Property`. Lambda khac dang (`x => x.A.B`, bieu thuc) -> `ArgumentException` (`SortOption.cs:46-48`) |
| `SortBuilder<T>.By(string property, bool descending = false)` | Them tieu chi theo ten thuoc tinh (du lieu client) |
| `SortBuilder<T>.Parse(string sort)` | Them cac tieu chi tu chuoi, vi du `"createdDate desc, id"` hoac `"-createdDate,id"` (`SortOption.cs:57-86`). Chuoi rong -> khong them gi. Chi nhan biet token `desc` va tien to `-` |
| `SortBuilder<T>.Resolve(sorting)` (internal) | Chay delegate; `sorting == null` hoac builder rong -> `null` (`SortOption.cs:201-206`) |
| `SortOptionExtensions.ApplySorting(query, SortOption[], IEntityType)` (internal) | Tieu chi **dau** -> `OrderBy`, cac tieu chi sau -> `ThenBy`; ten thuoc tinh **khong phan biet hoa thuong**, duoc doi chieu voi `entityType.GetProperties()` cua model EF; ten khong hop le/khong map bi **bo qua** (khong loi); danh sach rong/`null` hoac khong co ten hop le -> giu nguyen query. Dich xuong SQL bang `EF.Property` (`SortOption.cs:98-144`) |

Trong `CoreSQL`, `ApplySorting` duoc goi sau `Where` va **truoc** `Select(selector)`, voi `createDbContext.Model.FindEntityType(typeof(TEntity))`. `sorting` **chi** ap dung cho cac `Find*` nhom EF; khong ap dung cho `FindOneWithScript*`/`FindAllWithScriptAsync` va `FindByIdAsync`.

**Helper ghi `CoreSQLWriteHelper`** (`FTELSRCore.Shared/Data/SQL/Core/CoreSQLWriteHelper.cs`, `internal static`)

| Ham | Hanh vi |
|---|---|
| `ApplyUpdate<TEntity>(DbContext, TEntity)` (`:36-47`) | `Set<TEntity>().Update(entity)` roi voi moi cot trong `CreationColumns` (`CreatedUser`, `CreatedDate`, `CreatedUserCode`, `CreatedUserOrganization`, `CreatedUserRegionId`, `CreatedUserLocationId`, `CreatedUserBranchId` — `:21-30`) ma model EF co, dat `IsModified = false` -> cac cot nay **khong bi ghi de** |
| `ApplyUpdateRange<TEntity>(DbContext, IEnumerable<TEntity>)` (`:53-59`) | Lap qua tung entity goi `ApplyUpdate` |
| `IsSoftDeleted<TEntity>(DbContext, TEntity)` (`:65-71`) | `true` neu model co property `IsDeleted` va gia tri hien tai la `true`; entity khong co cot `IsDeleted` -> `false` |
| `SaveAsync<TContext>(context, pipeline, logger, auditLog, ct)` (`:83-112`) | Neu `context.Database.CurrentTransaction != null` -> goi `SaveChangesAsync(audit, ct)` **truc tiep, khong retry** (`:94-98`); nguoc lai boc trong `pipeline.ExecuteAsync` (`:100-104`). Bat `DbUpdateConcurrencyException` -> `logger.FailLogic(...)` va `return 0` (`:106-111`); exception khac noi len |

---

## 2. Chi tiet API

### 2.1 FindOneWithScriptAsync&lt;TDto&gt;

**Signature** (`CoreSQL.cs:66-71`)

```csharp
public virtual async Task<TDto> FindOneWithScriptAsync<TDto>(
    string scriptSQLQuery,
    DynamicParameters parameters,
    int commandTimeout = 30,
    CommandType commandType = CommandType.Text,
    CancellationToken cancellationToken = default)
```

**Muc dich** — Thuc thi mot script SQL (hoac stored procedure) qua Dapper va tra ve **dong dau tien** cua tap ket qua, map sang `TDto`. Khi `commandType` la `CommandType.Text`, than ham **noi them** `SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;` vao truoc script (`CoreSQL.cs:82-90`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `scriptSQLQuery` | `string` | Co | `string.IsNullOrWhiteSpace` -> log `FailLogic` + `return default` (`CoreSQL.cs:75-80`). **Khong** kiem tra noi dung, khong sanitize | — |
| `parameters` | `DynamicParameters` | Khong (theo code) | **Khong co null-check.** Truyen `null` xuong Dapper la hop le (Dapper coi nhu khong co tham so) | — (khong co default, caller phai truyen) |
| `commandTimeout` | `int` | Khong | **Khong validate.** Gia tri am/0 duoc truyen thang xuong `CommandDefinition` | `30` |
| `commandType` | `CommandType` | Khong | Dung trong `switch` tai `CoreSQL.cs:82`: `CommandType.Text` -> noi prefix; moi gia tri khac -> giu nguyen script | `CommandType.Text` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` o dong dau (`CoreSQL.cs:73`) | `default` |

**Output** — `Task<TDto>`.
- `scriptSQLQuery` rong/whitespace -> `default(TDto)` (`null` voi reference type, `0`/`false` voi value type) va **da ghi log** `FailLogic`.
- Query chay duoc nhung khong co dong nao -> `default(TDto)` (do `QueryFirstOrDefaultAsync` tai `Dapper/DapperSQLDBContext.cs:80`), **khong co log**.
- Co dong -> instance `TDto` do Dapper map.
- Loi SQL -> **khong tra ve gi**, exception duoc nem ra ngoai.

-> Caller **khong the phan biet** "script rong", "khong co du lieu", va "gia tri that bang default" chi qua gia tri tra ve.

**Dieu kien xu ly** (theo thu tu thuc thi)
1. `cancellationToken.ThrowIfCancellationRequested()` — `CoreSQL.cs:73`.
2. Guard `string.IsNullOrWhiteSpace(scriptSQLQuery)` -> log + `return default` — `CoreSQL.cs:75-80`.
3. `switch (commandType)`: `CommandType.Text` -> `sqlQuery` = `"SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;" + scriptSQLQuery` (interpolated string); mac dinh -> `sqlQuery = scriptSQLQuery` — `CoreSQL.cs:82-90`.
4. `_pipelineRead.ExecuteAsync(...)` goi `_dapperDbContext.Value.GetOne<TDto>(...)` — `CoreSQL.cs:92-102`.

**Side effect** — Khoi tao mot `SqlConnection` **moi** cho moi lan goi (`Dapper/DapperSQLDBContext.cs:77-78`); `ConfigurationHelpers.CreateConnection` chi `new SqlConnection(...)` va **khong tu mo** (`Dapper/Helpers/ConfigurationHelpers.cs:16-19`) — Dapper mo khi thuc thi, `await using` dispose ngay sau do. Ghi log khi guard chan. Dat isolation level `READ UNCOMMITTED` tren session cua connection do. Khong mutate tham so dau vao. Khong ghi DB (nhung xem "Gioi han").

**Error handling** — **Khong co try/catch.** Moi exception (`SqlException`, `TimeoutException`, `OperationCanceledException`, loi map Dapper) deu noi len caller. Truoc khi noi len, Polly `_pipelineRead` co the retry / mo circuit breaker tuy cau hinh pipeline duoc inject. Exception **khong duoc ghi log** o lop nay.

**Khi nao NEN dung** — Truy van doc phuc tap (join nhieu bang, CTE, window function) ma EF Core sinh SQL khong toi uu; goi stored procedure tra ve 1 dong (dat `commandType = CommandType.StoredProcedure`); can doc "ban" (dirty read) de tranh block tren bang nong.

**Khi nao KHONG dung** — Khi can doc nhat quan (isolation level bi ha xuong `READ UNCOMMITTED`, co the doc du lieu chua commit). Khi script duoc ghep tu input nguoi dung (xem "Gioi han"). Khi can biet chinh xac "khong co dong nao" so voi "gia tri default". Khi can chay trong transaction do caller mo — method nay luon mo connection rieng, **khong** tham gia transaction cua caller.

**Gioi han**
- **Nguy co SQL injection**: `scriptSQLQuery` chi bi kiem tra rong, khong kiem tra noi dung. Neu caller noi chuoi tu input ben ngoai vao `scriptSQLQuery`, cau lenh doc hai se duoc thuc thi nguyen van. `DynamicParameters` chi an toan cho phan **gia tri** duoc tham so hoa, khong bao ve phan chuoi cau lenh.
- Vi `sqlQuery` duoc ghep bang interpolated string (`CoreSQL.cs:84-88`), method **cho phep thuc thi moi cau lenh** ke ca `INSERT`/`UPDATE`/`DELETE`/DDL — ten method (`FindOne...`) va guard deu khong ngan dieu do. Day la method "doc" chi theo quy uoc dat ten.
- `READ UNCOMMITTED` duoc ap dat **cung** cho `CommandType.Text`, caller khong co tham so nao de tat.
- Khong co gioi han `TOP`/`ROWCOUNT`; script tu chiu trach nhiem.
- Tham so lambda cua Polly duoc dat ten `cancellationToken` (`CoreSQL.cs:93`) trung ten tham so method — token thuc su truyen xuong Dapper la token do Polly cap, khong phai truc tiep tham so method.
- `TDto` khong co rang buoc generic -> trinh bien dich khong dam bao Dapper map duoc.

---

### 2.2 FindAllWithScriptAsync&lt;TDto&gt;

**Signature** (`CoreSQL.cs:116-121`)

```csharp
public virtual async Task<IEnumerable<TDto>> FindAllWithScriptAsync<TDto>(
    string scriptSQLQuery,
    DynamicParameters parameters,
    int commandTimeout = 30,
    CommandType commandType = CommandType.Text,
    CancellationToken cancellationToken = default)
```

**Muc dich** — Thuc thi script SQL qua Dapper va tra ve **toan bo** tap ket qua map sang `IEnumerable<TDto>`. Cung co che noi prefix `READ UNCOMMITTED` nhu 2.1.

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `scriptSQLQuery` | `string` | Co | `string.IsNullOrWhiteSpace` -> log `FailLogic` + **`return null`** (`CoreSQL.cs:125-130`) | — |
| `parameters` | `DynamicParameters` | Khong (theo code) | Khong co null-check | — |
| `commandTimeout` | `int` | Khong | Khong validate | `30` |
| `commandType` | `CommandType` | Khong | `switch` nhu 2.1 (`CoreSQL.cs:132-140`) | `CommandType.Text` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`CoreSQL.cs:123`) | `default` |

**Output** — `Task<IEnumerable<TDto>>`.
- `scriptSQLQuery` rong/whitespace -> **`null`** (`CoreSQL.cs:129`). **Khong phai** collection rong.
- Query chay duoc nhung 0 dong -> `IEnumerable<TDto>` **rong** (Dapper `QueryAsync` tra collection rong — `Dapper/DapperSQLDBContext.cs:116`).
- Co dong -> collection da buffer day du (Dapper `QueryAsync` mac dinh `buffered = true`).
- Loi SQL -> exception noi len.

> [!WARNING]
> Day la **diem khong nhat quan quan trong**: `FindAllWithScriptAsync` tra `null` khi guard chan, trong khi `FindAllAsync`, `FindAllAsync<TDto>`, `FindAllSortDeletedAsync`, `FindAllSortDeletedAsync<TDto>` deu tra `[]` (collection rong) khi khong co du lieu (`CoreSQL.cs:510`, `:548`, `:583`, `:617`). Caller `foreach` truc tiep tren ket qua cua `FindAllWithScriptAsync` se gap `NullReferenceException`. Ngoai ra `FindOneWithScriptAsync` va `FindOneWithScalarScriptAsync` trong cung nhom lai tra `default` chu khong phai `null` tuong minh (voi `TDto` la value type, `default` = null).

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` — `CoreSQL.cs:123`.
2. Guard rong -> log + `return null` — `CoreSQL.cs:125-130`.
3. `switch (commandType)` noi prefix `READ UNCOMMITTED` cho `CommandType.Text` — `CoreSQL.cs:132-140`.
4. `_pipelineRead.ExecuteAsync` -> `_dapperDbContext.Value.GetAll<TDto>(...)` — `CoreSQL.cs:142-152`.

**Side effect** — Mo/dispose mot `SqlConnection` rieng. Ghi log khi guard chan. Dat `READ UNCOMMITTED`. Khong mutate dau vao.

**Error handling** — Khong co try/catch; exception noi len caller sau khi Polly `_pipelineRead` xu ly retry/CB. Khong log exception.

**Khi nao NEN dung** — Doc danh sach bang SQL toi uu tay, bao cao, goi stored procedure tra nhieu dong.

**Khi nao KHONG dung** — Khi caller khong xu ly duoc gia tri `null` tra ve. Khi can phan trang tren server (method khong co tham so paging — phai tu viet `OFFSET/FETCH` trong script). Khi tap ket qua rat lon (toan bo duoc buffer vao bo nho). Khi can doc trong transaction cua caller.

**Gioi han**
- **Nguy co SQL injection** giong 2.1: `scriptSQLQuery` khong duoc validate noi dung.
- Tra `null` thay vi `[]` -> bay `NullReferenceException`.
- Buffer toan bo ket qua, khong co streaming, khong co limit dong.
- `READ UNCOMMITTED` hardcode cho `CommandType.Text`.
- Khong tham gia transaction/connection cua caller.

---

### 2.3 FindOneWithScalarScriptAsync&lt;TDto&gt;

**Signature** (`CoreSQL.cs:166-171`)

```csharp
public virtual async Task<TDto> FindOneWithScalarScriptAsync<TDto>(
    string scriptSQLQuery,
    DynamicParameters parameters,
    int commandTimeout = 30,
    CommandType commandType = CommandType.Text,
    CancellationToken cancellationToken = default)
```

**Muc dich** — Thuc thi script SQL va lay ve **mot gia tri don** (scalar) qua `ExecuteScalarAsync` (`Dapper/DapperSQLDBContext.cs:153`), thuong dung cho `COUNT`, `SUM`, `MAX`, hoac lay 1 cot cua 1 dong.

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `scriptSQLQuery` | `string` | Co | `string.IsNullOrWhiteSpace` -> log + `return default` (`CoreSQL.cs:175-180`) | — |
| `parameters` | `DynamicParameters` | Khong (theo code) | Khong co null-check | — |
| `commandTimeout` | `int` | Khong | Khong validate | `30` |
| `commandType` | `CommandType` | Khong | `switch` noi prefix cho `CommandType.Text` (`CoreSQL.cs:182-190`) | `CommandType.Text` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`CoreSQL.cs:173`) | `default` |

**Output** — `Task<TDto>`.
- Guard chan -> `default(TDto)`.
- Khong co dong nao / cot tra ve `NULL` -> `default(TDto)` (hanh vi cua `ExecuteScalarAsync`).
- Co gia tri -> gia tri da convert sang `TDto`.
- Loi SQL hoac khong convert duoc kieu -> exception noi len.

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` — `CoreSQL.cs:173`.
2. Guard rong -> log + `return default` — `CoreSQL.cs:175-180`.
3. `switch (commandType)` — `CoreSQL.cs:182-190`.
4. `_pipelineRead.ExecuteAsync` -> `_dapperDbContext.Value.GetOneExecute<TDto>(...)` — `CoreSQL.cs:192-202`.

**Side effect** — Mo/dispose `SqlConnection` rieng; ghi log khi guard chan; dat `READ UNCOMMITTED`. Khong mutate dau vao.

**Error handling** — Khong co try/catch; exception noi len caller. Khong log exception.

**Khi nao NEN dung** — Lay `COUNT(*)`, `EXISTS`-kieu-`SELECT 1`, `SUM`, hoac mot `id`/`code` duy nhat.

**Khi nao KHONG dung** — Khi can phan biet "`NULL` trong DB" voi "khong co dong" (ca hai deu tra `default`). Khi `TDto` la struct khong nullable ma `default` la gia tri nghiep vu co y nghia (vi du `int` `0`). Khi script tra nhieu cot/nhieu dong can dung du (chi cot dau cua dong dau duoc lay).

**Gioi han**
- **Nguy co SQL injection** giong 2.1 va 2.2.
- `default` bi dung cho ca 3 tinh huong khac nhau (guard, khong co dong, gia tri `NULL`).
- `READ UNCOMMITTED` hardcode.
- Khong tham gia transaction cua caller.

---

### 2.4 IsExecuteNonQueryAsync

**Signature** (`CoreSQL.cs:217-224`; than ham den `:246`)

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

**Muc dich** — Thuc thi mot cau lenh SQL non-query (`INSERT`/`UPDATE`/`DELETE`/DDL/stored procedure) **tren `DbConnection` va `DbTransaction` do caller cung cap**, tra `true` neu so dong bi anh huong **`!= 0`** (`CoreSQL.cs:245`). Nhu vay proc co `SET NOCOUNT ON` (Dapper tra `-1`) van duoc coi la thanh cong (`true`); chi `0` dong moi la `false` (`CoreSQL.cs:235` ghi chu y nay). Day la method ghi raw SQL duy nhat cua class.

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `scriptSQLQuery` | `string` | Co | `string.IsNullOrWhiteSpace` -> log `FailLogic` + `return false` (`CoreSQL.cs:228-233`). Khong kiem tra noi dung | — |
| `context` | `DbConnection` | Co (thuc te) | **Khong co null-check.** `null` -> `NullReferenceException` tai `CoreSQL.cs:236` | — |
| `transaction` | `DbTransaction` | Khong (theo Dapper) | **Khong co null-check.** `null` -> Dapper chay ngoai transaction | — |
| `parameters` | `DynamicParameters` | Khong (theo code) | Khong co null-check | — |
| `commandTimeout` | `int` | Khong | Khong validate | `30` |
| `commandType` | `CommandType` | Khong | Truyen thang xuong Dapper. **Khong** co `switch` noi `READ UNCOMMITTED` nhu 2.1–2.3 | `CommandType.Text` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` o dau method (`CoreSQL.cs:226`) **va** duoc truyen xuong Dapper qua `new CommandDefinition(..., cancellationToken: cancellationToken)` (`CoreSQL.cs:237-243`) -> huy duoc cau lenh dang chay | `default` |

**Output** — `Task<bool>`.
- `scriptSQLQuery` rong/whitespace -> `false`, co log `FailLogic`.
- Thuc thi thanh cong va `rowsAffected != 0` -> `true` (gom ca `rowsAffected > 0` va `-1` khi script/proc co `SET NOCOUNT ON`).
- Thuc thi thanh cong nhung `rowsAffected == 0` (vi du `UPDATE` khong match dong nao) -> `false`, **khong co log**.
- Cancellation (token bi huy giua chung) -> `OperationCanceledException` noi len.
- Loi SQL -> exception noi len (khong tra `false`).

-> `false` mang **hai nghia khac nhau**: "script rong" va "khong co dong nao bi anh huong".

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` — `CoreSQL.cs:226`.
2. Guard `string.IsNullOrWhiteSpace(scriptSQLQuery)` -> log + `return false` — `CoreSQL.cs:228-233`.
3. Goi `context.ExecuteAsync(new CommandDefinition(commandText, parameters, transaction, commandTimeout, commandType, cancellationToken: cancellationToken))` va so sanh `affected != 0` — `CoreSQL.cs:235-245`. Extension `ExecuteAsync` den tu `using static Dapper.SqlMapper;` (`CoreSQL.cs:10`).

**Side effect** — **Ghi du lieu vao DB** (bat ky cau lenh nao caller truyen vao). Su dung connection/transaction cua caller -> tham gia vao transaction dang mo cua caller. Ghi log khi guard chan. Khong mutate tham so dau vao. **Khong** mo/dong connection (caller chiu trach nhiem mo connection truoc — Dapper se tu mo neu connection dang `Closed`, nhung khi co `transaction` thi connection buoc phai dang mo).

**Error handling** — Khong co try/catch; moi `SqlException`/`InvalidOperationException`/`NullReferenceException` noi len caller (gom `OperationCanceledException` khi token bi huy). **Khong co Polly pipeline** (co chu dich, vi chay trong transaction cua caller) -> khong retry, khong circuit breaker. Khong log exception. Khong rollback transaction (caller chiu trach nhiem).

**Khi nao NEN dung** — Can chay DML/DDL raw SQL ben trong mot transaction do `IUnitOfWork` hoac caller quan ly; cac thao tac bulk ma EF Core khong dien dat hieu qua; goi stored procedure ghi du lieu.

**Khi nao KHONG dung** — Khi can biet **so dong** bi anh huong (method chi tra `bool`, thong tin `rowsAffected` bi mat). Khi can phan biet "script rong" voi "0 dong bi anh huong" (deu la `false`). Khi can resilience (khong co retry/CB). Khi can domain event — method nay **bo qua hoan toan** `AuditModel` va co che `OnBeforeSaveChanges`/`DispatchDomainEvents` cua `WriteDbContext.SaveChangesAsync` (khong set `IsDeleted`/`CreatedDate`/`ModifiedDate`, khong publish domain event). Luu y: phan **ghi audit log** thi cac overload EF Core cung khong lam duoc, vi `DetectChangesAudit` luon tra `[]` (`WriteDbContext.cs:356`). Khi script duoc ghep tu input ben ngoai.

**Gioi han**
- **Nguy co SQL injection cao nhat trong class**: day la method ghi, `scriptSQLQuery` khong duoc validate noi dung, va cau lenh duoc truyen nguyen van xuong Dapper.
- `context` va `transaction` **khong duoc null-check** -> `NullReferenceException` thay vi loi nghiep vu ro rang.
- `cancellationToken` **da duoc truyen** xuong Dapper (overload `SqlMapper.ExecuteAsync(IDbConnection, CommandDefinition)` tai `CoreSQL.cs:236-243`) — khac phien ban truoc, khi do token chi co tac dung o `ThrowIfCancellationRequested()`.
- `false` co **hai nghia**: "script rong" va "0 dong bi anh huong"; `true` gom ca truong hop `-1` (`SET NOCOUNT ON`), nen **khong the** dung gia tri tra ve de suy ra so dong chinh xac.
- XML doc cua `ICoreSQL.cs:76` van ghi "ket qua > 0" (loi thoi so voi code `!= 0`); XML doc cua `CoreSQL.cs:215` da dung.
- Khong co Polly pipeline (khac toan bo cac method con lai; co chu dich vi chay trong transaction cua caller).
- XML doc tai `CoreSQL.cs:210` mo ta `context` la "Đối tượng DbContext để truy cập cơ sở dữ liệu", nhung kieu that la `DbConnection` — mau thuan giua tai lieu va code.
- Thu tu tham so trong XML doc cua `ICoreSQL.cs:69-72` (`scriptSQLQuery`, `parameters`, `context`, `transaction`) khac thu tu tham so that (`scriptSQLQuery`, `context`, `transaction`, `parameters`).
- Bo qua `OnBeforeSaveChanges` va `DispatchDomainEvents` -> thay doi du lieu qua method nay khong duoc gan cac field audit cua `IBaseEntitySQL` va khong phat domain event. (Khong xac dinh duoc tu source code rang co "snapshot audit" nao bi mat: `DetectChangesAudit` trong `WriteDbContext` luon tra `[]` nen duong EF Core cung khong ghi audit log.)

---

### 2.5 FindByIdAsync

**Signature** (`CoreSQL.cs:255-256`)

```csharp
public virtual async Task<TEntity> FindByIdAsync(
    object id, CancellationToken cancellationToken = default)
```

**Muc dich** — Tim entity theo **khoa chinh** bang EF Core `DbSet<TEntity>.FindAsync` tren `DBContextRead`, kiem tra **soft delete** bang `CoreSQLWriteHelper.IsSoftDeleted` (`CoreSQL.cs:282`), roi chuyen entity sang trang thai `Detached` khoi change tracker (`CoreSQL.cs:284`). Ban ghi co `IsDeleted = true` bi coi nhu khong ton tai -> tra `null` (thong nhat voi cac ham `FindOne*`/`FindAll*`, `CoreSQL.cs:281`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `id` | `object` | Co | `id == null` -> log `FailLogic` + `return null` (`CoreSQL.cs:260-265`). **Khong** kiem tra kieu co khop khoa chinh | — |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`CoreSQL.cs:258`) | `default` |

**Output** — `Task<TEntity>`.
- `id` la `null` -> `null`, co log `FailLogic`.
- Khong tim thay -> `null` (tu `FindAsync`, `CoreSQL.cs:276-279`), khong co log.
- Tim thay nhung ban ghi xoa mem (entity co cot `IsDeleted` va gia tri `true`) -> `null` (`CoreSQL.cs:286`), khong co log. Entity **khong co** cot `IsDeleted` -> `IsSoftDeleted` tra `false`, khong loi, tra entity binh thuong.
- Tim thay va chua xoa mem -> instance `TEntity` da `Detached`.
- Kieu `id` khong khop kieu khoa chinh -> exception tu EF Core noi len.

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` — `CoreSQL.cs:258`.
2. Guard `id == null` -> log + `return null` — `CoreSQL.cs:260-265`.
3. `_pipelineRead.ExecuteAsync`: tao `DBContextRead` qua factory (`CoreSQL.cs:270-271`), goi `Set<TEntity>().FindAsync(keyValues: [id], ct)` (`CoreSQL.cs:273-274`).
4. `entity is null` -> `return null` (`CoreSQL.cs:276-279`).
5. `isSoftDeleted = CoreSQLWriteHelper.IsSoftDeleted(createDbContext, entity)` (`CoreSQL.cs:282`) — tinh **truoc** khi detach, doc `IsDeleted` qua metadata EF (`CoreSQLWriteHelper.cs:65-71`).
6. `createDbContext.Entry(entity).State = EntityState.Detached` (`CoreSQL.cs:284`).
7. `return isSoftDeleted ? null : entity` (`CoreSQL.cs:286`); context duoc dispose boi `await using` khi callback ket thuc.

**Side effect** — Tao va dispose mot `DBContextRead` cho moi lan goi. Thay doi `EntityState` cua entry trong change tracker cua context tam do (context bi dispose ngay sau nen tac dong khong thoat ra ngoai). Ghi log khi guard chan. Khong ghi DB.

**Error handling** — Khong co try/catch. Exception noi len caller sau khi `_pipelineRead` xu ly. Khong log exception.

**Khi nao NEN dung** — Lay nhanh mot ban ghi con hieu luc khi da biet khoa chinh (ban ghi xoa mem tu dong bi loai).

**Khi nao KHONG dung** — Khi **can doc chu dong ban ghi da soft delete theo id**: method nay tra `null` cho ban ghi `IsDeleted = true`, khong co tham so de tat — dung `FindOneAsync`/`FindOneSortDeletedAsync(filters, isDeleted: true)`. Khi entity co **composite key**: code truyen `keyValues: [id]` — chi mot gia tri, nen khoa phuc hop se loi. Khi can entity co tracking de cap nhat (entity da bi detach va context da dispose).

**Gioi han**
- `id` kieu `object` -> khong co kiem tra kieu tai compile time; loi chi phat hien luc chay.
- Chi ho tro **khoa chinh mot cot** (`keyValues: [id]` tai `CoreSQL.cs:274`).
- Loc soft delete: chi nhan biet property ten `IsDeleted` co gia tri `true` (`CurrentValue is true`); cot khac ten hoac kieu khac `bool` khong duoc coi la xoa mem. Entity khong co cot `IsDeleted` -> bo qua (khac nhom `*SortDeletedAsync` se loi).
- Khong co tham so `sorting`/`selector` (khac cac `Find*` khac).
- `FindAsync` **khong** dung `AsNoTracking` (khac cac method `Find*` khac); code phai detach thu cong.
- Khong co projection sang DTO.

---

### 2.6 FindOneSortDeletedAsync&lt;TDto&gt; (filters, isDeleted, selector, sorting, cancellationToken)

**Signature** (`CoreSQL.cs:300-305`)

```csharp
public virtual async Task<TDto> FindOneSortDeletedAsync<TDto>(
    Expression<Func<TEntity, bool>>[] filters,
    bool isDeleted = false,
    Expression<Func<TEntity, TDto>> selector = null,
    Func<SortBuilder<TEntity>, SortBuilder<TEntity>> sorting = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** — Lay entity **dau tien** (sau khi sap xep theo `sorting`, neu co) thoa man dieu kien `IsDeleted == isDeleted` **va** toan bo `filters`, roi tra ve `TDto`: neu co `selector` thi chieu **server-side** xuong SQL, neu khong thi lay ca entity roi map bang reflection (`ProjectTo`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `filters` | `Expression<Func<TEntity, bool>>[]` | Khong | `filters is not null && filters.Length > 0` moi ap dung (`CoreSQL.cs:319-322`). `null` hoac mang rong -> chi con dieu kien `IsDeleted`. **Khong** kiem tra phan tu `null` ben trong mang | — |
| `isDeleted` | `bool` | Khong | Khong validate; dung truc tiep trong `EF.Property<bool>(x, IsDeleted) == isDeleted` (`CoreSQL.cs:317`) | `false` |
| `selector` | `Expression<Func<TEntity, TDto>>` | Khong | `selector is not null` -> `Select(selector)` dich xuong SQL (`CoreSQL.cs:326-329`). `null` -> lay entity roi `ProjectTo<TEntity, TDto>()` trong bo nho (`CoreSQL.cs:331-333`) | `null` |
| `sorting` | `Func<SortBuilder<TEntity>, SortBuilder<TEntity>>` | Khong | Xem "Kieu `SortOption` / `SortBuilder<T>`" o 1.4. `null`/rong -> khong sap xep; ten thuoc tinh khong hop le bi bo qua (khong loi). Ap qua `ApplySorting` (`CoreSQL.cs:324`) | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`CoreSQL.cs:307`) | `default` |

**Output** — `Task<TDto>`.
- Khong tim thay -> `default(TDto)` (voi `selector`: `FirstOrDefaultAsync` cua `Select(selector)`; khong `selector`: `CoreSQL.cs:333` `result is null ? default : ...`).
- Tim thay, co `selector` -> `TDto` do EF Core dung tu bieu thuc `selector`.
- Tim thay, khong `selector` -> `TDto` moi duoc tao boi `Activator.CreateInstance` va copy property cung ten.
- Loi (vi du `TEntity` khong co property `IsDeleted`) -> exception noi len.

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` — `CoreSQL.cs:307`.
2. `_pipelineRead.ExecuteAsync`: tao `DBContextRead` (`CoreSQL.cs:312-313`).
3. `query = createDbContext.Set<TEntity>()` (`CoreSQL.cs:315`).
4. **Luon** them `Where(x => EF.Property<bool>(x, "IsDeleted") == isDeleted)` (`CoreSQL.cs:317`) — dieu kien soft delete duoc ap **truoc** cac filter.
5. Neu `filters` khong null va co phan tu -> `filters.Aggregate(query, (current, filter) => current.Where(filter))` (`CoreSQL.cs:319-322`) -> **AND**.
6. `ApplySorting(SortBuilder<TEntity>.Resolve(sorting), Model.FindEntityType(typeof(TEntity)))` (`CoreSQL.cs:324`) — tieu chi dau la `OrderBy`, cac tieu chi sau la `ThenBy`; khong co tieu chi hop le thi giu nguyen query.
7. Nhanh `selector is not null` -> `AsNoTracking().Select(selector).FirstOrDefaultAsync(ct)` va **ket thuc** (`CoreSQL.cs:326-329`).
8. Nhanh con lai -> `AsNoTracking().FirstOrDefaultAsync(ct)` roi `ProjectTo<TEntity, TDto>()` (`CoreSQL.cs:331-333`) — **ca hai buoc nam ben trong** callback cua `_pipelineRead`.

**Side effect** — Tao/dispose mot `DBContextRead`. Khong ghi DB, khong ghi log (method nay **khong** co `FailLogic`), khong mutate dau vao. Thuc thi delegate `sorting` cua caller (tren `SortBuilder`, khong tren `IQueryable`) nen side effect cua delegate (neu co) xay ra.

**Error handling** — Khong co try/catch. `ProjectTo` (nhanh khong `selector`) co `try/catch` rieng cho tung property va ghi log ra console qua `CommonBaseConstant.ConfigLoggerExceptionByConsole` (`Extensions/ProjectToExtensions.cs:56-59`) -> **loi map tung property bi nuot lang le**. `selector` chua bieu thuc EF Core khong dich duoc -> `InvalidOperationException` noi len. Lambda `sorting` khong dang `x => x.Property` don gian (vi du `x => x.A.B`, `x => x.A + 1`) -> `ArgumentException` tu `SortOption.GetPropertyName` (`SortOption.cs:48`), nem khi `Resolve` chay (`CoreSQL.cs:324`, trong callback pipeline). Cac exception khac noi len caller.

**Khi nao NEN dung** — Lay 1 ban ghi chua bi xoa mem theo dieu kien nghiep vu, can ban ghi **xac dinh** (moi nhat/lon nhat) nho `sorting`, va/hoac chi can vai cot (`selector`) de giam bang thong va bo chi phi reflection; khi `TEntity` chac chan co property `bool IsDeleted`.

**Khi nao KHONG dung** — Khi `TEntity` khong co property `bool IsDeleted` (query loi luc EF translate) — dung 2.9. Khi can sap xep theo bieu thuc tinh toan hoac thuoc tinh long nhau (SortBuilder chi nhan thuoc tinh scalar duoc map trong model EF) — dung overload cu 2.7 (chi co tren class). Khi `TDto` khong co constructor khong tham so **va** khong truyen `selector` (xem "Gioi han").

**Gioi han**
- Ten property soft delete **hardcode** `"IsDeleted"` (`CoreSQL.cs:27`); khong co tham so cau hinh.
- `EF.Property<bool>` yeu cau property kieu `bool` **khong nullable** trong model EF Core; `bool?` se khong khop.
- `sorting` chi sap xep theo thuoc tinh scalar co trong `entityType.GetProperties()` cua model EF; thuoc tinh navigation hoac ten sai bi **bo qua im lang** (khong log) -> tra ban ghi khong dung thu tu ma khong co dau hieu loi.
- Khi `sorting` null/rong/khong co ten hop le -> **khong co `OrderBy`** -> `FirstOrDefaultAsync` tra ban ghi khong xac dinh neu nhieu dong khop.
- `ProjectTo` (khi khong `selector`) dung `Activator.CreateInstance(typeof(TDto))` (`Extensions/ProjectToExtensions.cs:29`) -> `TDto` phai co ctor public khong tham so, neu khong se nem exception luc chay. Loi nay nam **ben trong** `_pipelineRead` nhung khong thuoc tap loi ma `SqlResiliencePolicyFactory` retry (chi `SqlException` co ma trong tap retry, `SocketException`, `TimeoutException`, `DbException` — `SqlResiliencePolicyFactory.cs:241-259`) nen thuc te khong bi retry va khong tinh vao circuit breaker (CB chi xet loi connection-level — `:268-276`).
- `ProjectTo` chay reflection moi lan goi, khong cache metadata; chi map property **cung ten**.
- Ten method co chu "Sort" nhung chu "Sort" o day mang nghia loc theo trang thai deleted; viec sap xep do tham so `sorting`.
- Khong co tham so de "bo qua" dieu kien `IsDeleted` — luon phai chon `true` hoac `false`.

---

### 2.7 FindOneSortDeletedAsync&lt;TDto&gt; (filters, Func&lt;IQueryable, IOrderedQueryable&gt; sorting, isDeleted, selector, cancellationToken) — overload cu, chi co tren class

**Signature** (`CoreSQL.cs:351-356`)

```csharp
public virtual async Task<TDto> FindOneSortDeletedAsync<TDto>(
    Expression<Func<TEntity, bool>>[] filters,
    Func<IQueryable<TEntity>, IOrderedQueryable<TEntity>> sorting,
    bool isDeleted = false,
    Expression<Func<TEntity, TDto>> selector = null,
    CancellationToken cancellationToken = default)
```

> [!NOTE]
> Overload nay **khong duoc khai bao trong `ICoreSQL`** — chi ton tai tren class. Ly do duoc ghi trong XML doc (`CoreSQL.cs:340-342`): `sorting` la delegate da bien dich (khong phai expression tree) nen khong the dich tham so kieu nhu `ReplaceParameters<TFrom,TTo>` de tai su dung cho lop `CoreSQL<TEntityFrom, TEntityTo, ...>`. He qua: code phu thuoc vao `ICoreSQL` (mock, DI theo interface) **khong goi duoc** overload nay. Tu khi overload 2.6 co `sorting` kieu `SortBuilder`, overload nay chi con y nghia khi can sap xep tuy y bang LINQ (bieu thuc tinh toan, thuoc tinh long nhau) — thu tu tham so cua no (`filters`, `sorting`, `isDeleted`, `selector`) cung **khac** 2.6 (`filters`, `isDeleted`, `selector`, `sorting`).

**Muc dich** — Giong 2.6 nhung `sorting` la delegate LINQ tren `IQueryable<TEntity>` (khong phai `SortBuilder`), do do sap xep duoc theo bat ky bieu thuc nao ma EF Core dich duoc.

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `filters` | `Expression<Func<TEntity, bool>>[]` | Khong | `filters is not null && filters.Length > 0` moi ap dung (`CoreSQL.cs:370-373`) | — |
| `sorting` | `Func<IQueryable<TEntity>, IOrderedQueryable<TEntity>>` | Khong | `sorting is not null` -> `query = sorting(query)` (`CoreSQL.cs:375-378`). Khong co default value -> caller **phai truyen** (co the truyen `null`) | — |
| `isDeleted` | `bool` | Khong | Dung trong `EF.Property<bool>` (`CoreSQL.cs:368`) | `false` |
| `selector` | `Expression<Func<TEntity, TDto>>` | Khong | `selector is not null` -> `readOnlyQuery.Select(selector).FirstOrDefaultAsync(ct)` (`CoreSQL.cs:382-385`) | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`CoreSQL.cs:358`) | `default` |

**Output** — `Task<TDto>`.
- Co `selector`: ket qua `Select(selector).FirstOrDefaultAsync(ct)` -> `default(TDto)` neu khong co dong.
- Khong `selector`: lay `TEntity` roi `result is null ? default : result.ProjectTo<TEntity, TDto>()` (`CoreSQL.cs:387-389`).
- Loi -> exception noi len.

**Dieu kien xu ly** (theo thu tu)
1. `ThrowIfCancellationRequested()` — `CoreSQL.cs:358`.
2. Tao `DBContextRead` trong `_pipelineRead.ExecuteAsync` — `CoreSQL.cs:363-364`.
3. `query = Set<TEntity>()` — `CoreSQL.cs:366`.
4. Ap `Where(EF.Property<bool>(x, "IsDeleted") == isDeleted)` — `CoreSQL.cs:368`.
5. Ap `filters` bang `Aggregate` neu co — `CoreSQL.cs:370-373`.
6. Ap `sorting(query)` neu `sorting is not null` — `CoreSQL.cs:375-378`. **Khong** di qua `SortBuilder`/`ApplySorting`.
7. `readOnlyQuery = query.AsNoTracking()` — `CoreSQL.cs:380`.
8. Nhanh `selector is not null` -> `Select(selector).FirstOrDefaultAsync(ct)` — `CoreSQL.cs:382-385`.
9. Nhanh con lai -> `FirstOrDefaultAsync(ct)` roi `ProjectTo` — `CoreSQL.cs:387-389`.

**Side effect** — Tao/dispose mot `DBContextRead`. Khong ghi DB, khong ghi log, khong mutate dau vao. `sorting` la delegate cua caller duoc **thuc thi** tren `IQueryable` -> side effect cua delegate (neu co) xay ra.

**Error handling** — Khong co try/catch. `selector` khong dich duoc -> `InvalidOperationException` noi len. Neu `sorting` tra `null` -> `query` bi gan `null` va `query.AsNoTracking()` (`CoreSQL.cs:380`) nem `NullReferenceException`.

**Khi nao NEN dung** — Can sap xep bang bieu thuc LINQ ma `SortBuilder` khong dien dat duoc (bieu thuc tinh toan, thuoc tinh long nhau), va goi truc tiep tren class (khong qua interface).

**Khi nao KHONG dung** — Khi code goi qua abstraction `ICoreSQL` (overload khong co trong interface). Khi chi can sap xep theo thuoc tinh scalar hoac nhan chuoi sap xep tu client — dung 2.6 (co `SortBuilder.Parse`, ten khong hop le bi bo qua an toan). Khi `TEntity` khong co `bool IsDeleted`.

**Gioi han**
- Khong co trong `ICoreSQL` -> kho mock/unit test qua interface; lop `CoreSQL<TEntityFrom, TEntityTo, ...>` khong co tuong duong.
- `sorting` la `Func<>` (delegate da bien dich) duoc ap truc tiep tren `IQueryable` nen van dich duoc sang SQL, nhung khong the dich tham so sang entity khac.
- Khong kiem tra `sorting` tra `null`.
- `IsDeleted` van hardcode.
- Khi khong truyen `selector`, van dung `ProjectTo` reflection voi day du gioi han nhu 2.6. `ProjectTo` o ca 2.6 va 2.7 deu nam **ben trong** `_pipelineRead.ExecuteAsync` (`CoreSQL.cs:333`, `:389`) -> hai overload nay hien **nhat quan** (truoc day 2.6 goi `ProjectTo` ngoai pipeline).

---

### 2.8 FindOneSortDeletedAsync (tra ve TEntity)

**Signature** (`CoreSQL.cs:403-407`)

```csharp
public virtual async Task<TEntity> FindOneSortDeletedAsync(
    Expression<Func<TEntity, bool>>[] filters,
    bool isDeleted = false,
    Func<SortBuilder<TEntity>, SortBuilder<TEntity>> sorting = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** — Giong 2.6 nhung tra ve **entity goc** `TEntity`, khong map DTO (khong co `selector`).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `filters` | `Expression<Func<TEntity, bool>>[]` | Khong | `filters is not null && filters.Length > 0` (`CoreSQL.cs:421-424`) | — |
| `isDeleted` | `bool` | Khong | `EF.Property<bool>(x, IsDeleted) == isDeleted` (`CoreSQL.cs:419`) | `false` |
| `sorting` | `Func<SortBuilder<TEntity>, SortBuilder<TEntity>>` | Khong | Nhu 2.6; `ApplySorting` tai `CoreSQL.cs:426` | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`CoreSQL.cs:409`) | `default` |

**Output** — `Task<TEntity>`; `null` neu khong tim thay (`FirstOrDefaultAsync` tai `CoreSQL.cs:428`). Khong co buoc `ProjectTo`.

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` — `CoreSQL.cs:409`.
2. `_pipelineRead.ExecuteAsync` -> tao `DBContextRead` (`CoreSQL.cs:414-415`).
3. `Where(EF.Property<bool>(x, "IsDeleted") == isDeleted)` — `CoreSQL.cs:419`.
4. Ap `filters` neu co — `CoreSQL.cs:421-424`.
5. `ApplySorting(...)` — `CoreSQL.cs:426`.
6. `AsNoTracking().FirstOrDefaultAsync(ct)` — `CoreSQL.cs:428`.

**Side effect** — Tao/dispose `DBContextRead`. Khong ghi DB, khong log, khong mutate dau vao.

**Error handling** — Khong co try/catch; exception noi len caller (gom `ArgumentException` neu lambda `sorting` khong don gian — xem 2.6).

**Khi nao NEN dung** — Can entity day du (vi du de dua sang `UpdateAsync`), co xet trang thai soft delete, co the kem thu tu.

**Khi nao KHONG dung** — Khi dinh dung entity tra ve de `UpdateAsync` **tren cung context** — entity den tu `DBContextRead`, o trang thai `AsNoTracking`, context da dispose. Khi `TEntity` khong co `bool IsDeleted`. Khi can sap xep bang bieu thuc LINQ tuy y (overload nay chi co `SortBuilder`; khong co ban `Func<IQueryable,...>` tra `TEntity`).

**Gioi han** — Giong 2.6 ve hardcode `IsDeleted` va viec ten thuoc tinh sai bi bo qua (khi do khong co `OrderBy`). Khong co paging. Entity tra ve **detached / no-tracking**.

---

### 2.9 FindOneAsync&lt;TDto&gt; (filters, selector, sorting, cancellationToken)

**Signature** (`CoreSQL.cs:443-447`)

```csharp
public virtual async Task<TDto> FindOneAsync<TDto>(
    Expression<Func<TEntity, bool>>[] filters,
    Expression<Func<TEntity, TDto>> selector = null,
    Func<SortBuilder<TEntity>, SortBuilder<TEntity>> sorting = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** — Lay entity dau tien thoa `filters` (**khong** ap dieu kien `IsDeleted`), co the sap xep, tra ve `TDto` bang `selector` (server-side) hoac `ProjectTo` (reflection).

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `filters` | `Expression<Func<TEntity, bool>>[]` | Khong | `filters is not null && filters.Length > 0` (`CoreSQL.cs:459-462`); neu khong co -> query **khong co `Where` nao** | — |
| `selector` | `Expression<Func<TEntity, TDto>>` | Khong | `selector is not null` -> `Select(selector)` xuong SQL (`CoreSQL.cs:466-469`); `null` -> `ProjectTo` trong bo nho | `null` |
| `sorting` | `Func<SortBuilder<TEntity>, SortBuilder<TEntity>>` | Khong | Nhu 2.6; `ApplySorting` tai `CoreSQL.cs:464` | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`CoreSQL.cs:449`) | `default` |

**Output** — `Task<TDto>`; `default(TDto)` neu khong tim thay (`CoreSQL.cs:473` cho nhanh `ProjectTo`), nguoc lai DTO tu `selector` hoac map bang reflection.

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` — `CoreSQL.cs:449`.
2. `_pipelineRead.ExecuteAsync` -> tao `DBContextRead` (`CoreSQL.cs:454-455`).
3. `query = Set<TEntity>()` (`CoreSQL.cs:457`); ap `filters` neu co (`CoreSQL.cs:459-462`).
4. `ApplySorting(...)` (`CoreSQL.cs:464`).
5. Co `selector` -> `AsNoTracking().Select(selector).FirstOrDefaultAsync(ct)` (`CoreSQL.cs:466-469`) va ket thuc.
6. Khong `selector` -> `AsNoTracking().FirstOrDefaultAsync(ct)` (`CoreSQL.cs:471`) roi `result is null ? default : result.ProjectTo<TEntity, TDto>()` (`CoreSQL.cs:473`) — nam **trong** callback pipeline.

**Side effect** — Tao/dispose `DBContextRead`. Khong ghi DB, khong log, khong mutate dau vao.

**Error handling** — Khong co try/catch; exception noi len. Loi map tung property (nhanh `ProjectTo`) bi nuot va log ra console. `ArgumentException` neu lambda `sorting` khong don gian.

**Khi nao NEN dung** — Doc 1 ban ghi cho entity **khong co** cot soft delete, hoac khi can lay ca ban ghi da bi soft delete; can thu tu xac dinh (`sorting`) va/hoac chi lay vai cot (`selector`).

**Khi nao KHONG dung** — Khi entity co soft delete va nghiep vu **khong** duoc thay ban ghi da xoa: method nay khong tu loai chung ra, phai tu them filter `x => x.IsDeleted == false` (hoac dung 2.6). Khi `filters` rong/null ma bang lon (query quet toan bang lay dong dau).

**Gioi han** — Khong paging. `ProjectTo` reflection khi khong co `selector` (yeu cau `TDto` co ctor khong tham so, khong cache metadata). Neu `sorting` null/rong/ten sai -> khong co `OrderBy` -> ket qua khong xac dinh khi nhieu dong khop. Khong co guard log khi `filters` null.

---

### 2.10 FindOneAsync (tra ve TEntity)

**Signature** (`CoreSQL.cs:486-489`)

```csharp
public virtual async Task<TEntity> FindOneAsync(
    Expression<Func<TEntity, bool>>[] filters,
    Func<SortBuilder<TEntity>, SortBuilder<TEntity>> sorting = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** — Giong 2.9 nhung tra ve `TEntity` goc, khong map DTO, khong ap `IsDeleted`.

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `filters` | `Expression<Func<TEntity, bool>>[]` | Khong | `filters is not null && filters.Length > 0` (`CoreSQL.cs:501-504`) | — |
| `sorting` | `Func<SortBuilder<TEntity>, SortBuilder<TEntity>>` | Khong | Nhu 2.6; `ApplySorting` tai `CoreSQL.cs:506` | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`CoreSQL.cs:491`) | `default` |

**Output** — `Task<TEntity>`; `null` neu khong tim thay (`CoreSQL.cs:508`).

**Dieu kien xu ly** — `ThrowIfCancellationRequested()` (`:491`) -> `_pipelineRead.ExecuteAsync` (`:493`) -> tao context (`:496-497`) -> `Set<TEntity>()` (`:499`) -> ap `filters` neu co (`:501-504`) -> `ApplySorting` (`:506`) -> `AsNoTracking().FirstOrDefaultAsync(ct)` (`:508`).

**Side effect** — Tao/dispose `DBContextRead`. Khong ghi DB, khong log, khong mutate dau vao.

**Error handling** — Khong co try/catch; exception noi len.

**Khi nao NEN dung** — Can entity day du cho entity khong co soft delete, hoac can ca ban ghi da xoa mem; can thu tu xac dinh.

**Khi nao KHONG dung** — Khi can tu dong loai ban ghi soft delete (dung 2.8). Khi can entity duoc EF theo doi de update (ket qua no-tracking, context da dispose).

**Gioi han** — Khong paging, khong projection, entity tra ve detached. `sorting` khong hop le -> khong co `OrderBy`.

---

### 2.11 FindAllSortDeletedAsync&lt;TDto&gt;

**Signature** (`CoreSQL.cs:524-529`)

```csharp
public virtual async Task<List<TDto>> FindAllSortDeletedAsync<TDto>(
    Expression<Func<TEntity, bool>>[] filters,
    bool isDeleted = false,
    Expression<Func<TEntity, TDto>> selector = null,
    Func<SortBuilder<TEntity>, SortBuilder<TEntity>> sorting = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** — Lay **toan bo** entity thoa `IsDeleted == isDeleted` va `filters` (co the sap xep), tra ve `List<TDto>` bang `selector` (server-side) hoac `ProjectTo`.

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `filters` | `Expression<Func<TEntity, bool>>[]` | Khong | `filters is not null && filters.Length > 0` (`CoreSQL.cs:543-546`) | — |
| `isDeleted` | `bool` | Khong | `EF.Property<bool>(x, IsDeleted) == isDeleted` (`CoreSQL.cs:541`) | `false` |
| `selector` | `Expression<Func<TEntity, TDto>>` | Khong | `selector is not null` -> `Select(selector).ToListAsync(ct)` (`CoreSQL.cs:550-553`) | `null` |
| `sorting` | `Func<SortBuilder<TEntity>, SortBuilder<TEntity>>` | Khong | Nhu 2.6; `ApplySorting` tai `CoreSQL.cs:548` | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`CoreSQL.cs:531`) | `default` |

**Output** — `Task<List<TDto>>`.
- Co `selector`: ket qua `ToListAsync` cua `Select(selector)` (rong thi la list rong do EF tra ve; khong qua buoc chuan hoa `[]` rieng).
- Khong `selector`, khong co ban ghi -> `[]` (`CoreSQL.cs:557`: `result.IsNullOrEmpty() ? [] : ...`).
- Khong `selector`, co ban ghi -> `List<TDto>` tu overload `ProjectTo<TEntity, TDto>(this List<TEntity>)` (`Extensions/ProjectToExtensions.cs:76`).
- **Khong bao gio tra `null`.**

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` — `CoreSQL.cs:531`.
2. `_pipelineRead.ExecuteAsync` -> tao `DBContextRead` (`CoreSQL.cs:536-537`).
3. `Where(EF.Property<bool>(x, "IsDeleted") == isDeleted)` — `CoreSQL.cs:541`.
4. Ap `filters` neu co — `CoreSQL.cs:543-546`.
5. `ApplySorting(...)` — `CoreSQL.cs:548`.
6. Co `selector` -> `AsNoTracking().Select(selector).ToListAsync(ct)` — `CoreSQL.cs:550-553`.
7. Khong `selector` -> `AsNoTracking().ToListAsync(ct)` (`CoreSQL.cs:555`) roi `result.IsNullOrEmpty() ? [] : result.ProjectTo<TEntity, TDto>()` (`CoreSQL.cs:557`) — nam **trong** callback pipeline.

**Side effect** — Tao/dispose `DBContextRead`. Khong ghi DB, khong log, khong mutate dau vao.

**Error handling** — Khong co try/catch trong `CoreSQL`. `ProjectTo` overload danh sach (nhanh khong `selector`) co **hai lop** try/catch: lop trong (`Extensions/ProjectToExtensions.cs:96-115`) nuot loi cua **tung property** — phan tu van duoc them vao danh sach voi property do o gia tri mac dinh; lop ngoai (`Extensions/ProjectToExtensions.cs:90-123`) nuot loi cua ca **mot phan tu** (ke ca loi `Activator.CreateInstance<TDto>()`) — phan tu do bi **loai khoi danh sach ket qua**. Ca hai chi log ra console. Nhanh co `selector` khong di qua `ProjectTo` nen khong bi hanh vi nuot loi nay.

**Khi nao NEN dung** — Lay danh sach ban ghi con hieu luc (hoac da xoa mem) cho entity co `bool IsDeleted`, tap ket qua nho/vua; nen truyen `selector` khi chi can vai cot.

**Khi nao KHONG dung** — Khi bang lon: **khong co `Skip`/`Take`/`TOP`**, toan bo dong khop filter duoc nap vao RAM (nhanh khong `selector` con map reflection) -> rui ro OOM/CPU cao. Khi `TEntity` khong co `bool IsDeleted`.

**Gioi han**
- **Khong co phan trang va khong co gioi han so dong.**
- `sorting` null/rong/ten sai -> khong co `OrderBy` -> thu tu tra ve khong xac dinh.
- `IsDeleted` hardcode `"IsDeleted"`, phai la `bool` khong nullable.
- Nhanh khong `selector`: `ProjectTo` overload danh sach chay reflection cho **tung phan tu** (`Extensions/ProjectToExtensions.cs:88-124`) -> chi phi ti le so dong x so property; yeu cau `TDto` co ctor public khong tham so (`Activator.CreateInstance<TDto>()` — `Extensions/ProjectToExtensions.cs:92`); loi goi nay nam **ben trong** khoi `try` cua vong lap (`ProjectToExtensions.cs:90-91`), bi bat tai `:120-123` -> phan tu bi **bo qua lang le** va method tra ve danh sach **thieu phan tu** (neu moi phan tu deu loi thi tra ve `[]`, caller khong phan biet duoc voi "khong co du lieu").

---

### 2.12 FindAllSortDeletedAsync (tra ve List&lt;TEntity&gt;)

**Signature** (`CoreSQL.cs:571-575`)

```csharp
public virtual async Task<List<TEntity>> FindAllSortDeletedAsync(
    Expression<Func<TEntity, bool>>[] filters,
    bool isDeleted = false,
    Func<SortBuilder<TEntity>, SortBuilder<TEntity>> sorting = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** — Giong 2.11 nhung tra ve `List<TEntity>` goc (khong co `selector`).

**Input hop le** — Giong 2.11 (tru `selector`): `filters` duoc ap khi `filters is not null && filters.Length > 0` (`CoreSQL.cs:590-593`); `isDeleted` mac dinh `false` (`CoreSQL.cs:573`, dung o `:588`); `sorting` qua `ApplySorting` (`CoreSQL.cs:595`); `cancellationToken` kiem tra tai `CoreSQL.cs:577`.

**Output** — `Task<List<TEntity>>`; `[]` neu khong co ban ghi, nguoc lai chinh danh sach tu `ToListAsync` (`CoreSQL.cs:601`: `result.IsNullOrEmpty() ? [] : result`). Khong bao gio `null`.

**Dieu kien xu ly** — `ThrowIfCancellationRequested()` (`:577`) -> `_pipelineRead.ExecuteAsync` (`:580`) -> tao context (`:583-584`) -> `Where(EF.Property<bool>(x, "IsDeleted") == isDeleted)` (`:588`) -> ap `filters` (`:590-593`) -> `ApplySorting` (`:595`) -> `AsNoTracking().ToListAsync(ct)` (`:597`) -> chuan hoa rong (`:601`, ngoai pipeline).

**Side effect** — Tao/dispose `DBContextRead`. Khong ghi DB, khong log, khong mutate dau vao.

**Error handling** — Khong co try/catch; exception noi len.

**Khi nao NEN dung** — Can danh sach entity day du (vi du de `UpdateAsync` hang loat) co xet soft delete, co the kem thu tu.

**Khi nao KHONG dung** — Bang lon (khong paging, khong limit). Entity khong co `bool IsDeleted`. Can entity duoc tracking (ket qua no-tracking tu context da dispose).

**Gioi han** — Khong paging, `IsDeleted` hardcode, entity tra ve detached; `sorting` ten sai bi bo qua -> thu tu khong xac dinh.

---

### 2.13 FindAllAsync&lt;TDto&gt;

**Signature** (`CoreSQL.cs:614-618`)

```csharp
public virtual async Task<List<TDto>> FindAllAsync<TDto>(
    Expression<Func<TEntity, bool>>[] filters,
    Expression<Func<TEntity, TDto>> selector = null,
    Func<SortBuilder<TEntity>, SortBuilder<TEntity>> sorting = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** — Lay toan bo entity thoa `filters` (**khong** ap `IsDeleted`), co the sap xep, tra ve `List<TDto>` bang `selector` hoac `ProjectTo`.

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `filters` | `Expression<Func<TEntity, bool>>[]` | Khong | `filters is not null && filters.Length > 0` (`CoreSQL.cs:630-633`); neu khong -> **lay toan bo bang** | — |
| `selector` | `Expression<Func<TEntity, TDto>>` | Khong | `selector is not null` -> `Select(selector).ToListAsync(ct)` (`CoreSQL.cs:637-640`) | `null` |
| `sorting` | `Func<SortBuilder<TEntity>, SortBuilder<TEntity>>` | Khong | Nhu 2.6; `ApplySorting` tai `CoreSQL.cs:635` | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`CoreSQL.cs:620`) | `default` |

**Output** — `Task<List<TDto>>`; co `selector`: ket qua `ToListAsync`; khong `selector`: `[]` khi khong co dong, nguoc lai `List<TDto>` map reflection (`CoreSQL.cs:644`).

**Dieu kien xu ly** — `ThrowIfCancellationRequested()` (`:620`) -> `_pipelineRead.ExecuteAsync` (`:622`) -> tao context (`:625-626`) -> `Set<TEntity>()` (`:628`) -> ap `filters` neu co (`:630-633`) -> `ApplySorting` (`:635`) -> co `selector`: `AsNoTracking().Select(selector).ToListAsync(ct)` (`:637-640`); khong: `AsNoTracking().ToListAsync(ct)` (`:642`) -> `result.IsNullOrEmpty() ? [] : result.ProjectTo<TEntity, TDto>()` (`:644`, trong pipeline).

**Side effect** — Tao/dispose `DBContextRead`. Khong ghi DB, khong log, khong mutate dau vao.

**Error handling** — Khong co try/catch; nhanh `ProjectTo` nuot loi map + log console; nhanh `selector` khong dich duoc -> `InvalidOperationException`.

**Khi nao NEN dung** — Doc danh sach cho entity khong co soft delete, hoac co y lay ca ban ghi da xoa mem; bang nho (danh muc, lookup table); can thu tu va/hoac chi vai cot.

**Khi nao KHONG dung** — **Khi goi voi `filters` la `null` hoac mang rong tren bang lon: query tro thanh `SELECT * FROM table` khong gioi han.** Khi entity co soft delete va nghiep vu khong duoc thay ban ghi da xoa. Khi can phan trang.

**Gioi han** — Khong paging, khong limit dong; nhanh khong `selector` dung `ProjectTo` reflection voi cac yeu cau ve `TDto` nhu 2.11 (phan tu map loi bi **loai khoi danh sach** thay vi nem exception).

---

### 2.14 FindAllAsync (tra ve List&lt;TEntity&gt;)

**Signature** (`CoreSQL.cs:657-660`)

```csharp
public virtual async Task<List<TEntity>> FindAllAsync(
    Expression<Func<TEntity, bool>>[] filters,
    Func<SortBuilder<TEntity>, SortBuilder<TEntity>> sorting = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** — Giong 2.13 nhung tra ve `List<TEntity>` goc (khong `selector`).

**Input hop le** — `filters` ap khi `filters is not null && filters.Length > 0` (`CoreSQL.cs:673-676`); `sorting` qua `ApplySorting` (`CoreSQL.cs:678`); `cancellationToken` kiem tra tai `CoreSQL.cs:662`.

**Output** — `Task<List<TEntity>>`; `[]` khi rong, nguoc lai danh sach entity (`CoreSQL.cs:684`). Khong bao gio `null`.

**Dieu kien xu ly** — `ThrowIfCancellationRequested()` (`:662`) -> `_pipelineRead.ExecuteAsync` (`:665`) -> tao context (`:668-669`) -> `Set<TEntity>()` (`:671`) -> ap `filters` (`:673-676`) -> `ApplySorting` (`:678`) -> `AsNoTracking().ToListAsync(ct)` (`:680`) -> chuan hoa rong (`:684`).

**Side effect** — Tao/dispose `DBContextRead`. Khong ghi DB, khong log, khong mutate dau vao.

**Error handling** — Khong co try/catch; exception noi len.

**Khi nao NEN dung** — Can danh sach entity day du cho bang nho, khong quan tam soft delete, co the kem thu tu.

**Khi nao KHONG dung** — `filters` rong tren bang lon (quet toan bang). Can paging. Can entity tracking.

**Gioi han** — Khong paging, khong limit, entity detached; `sorting` ten sai bi bo qua.

---

### 2.15 CreateAsync(TEntity, AuditModel, CancellationToken)

**Signature** (`CoreSQL.cs:695-698`)

```csharp
public virtual async Task<int> CreateAsync(
    TEntity entity,
    AuditModel auditLog = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** — Them **mot** entity: tu tao `DBContextWrite` tu factory, `AddAsync`, roi luu qua `CoreSQLWriteHelper.SaveAsync(createDbContext, _pipelineWrite, _logger, auditLog, ct)` (xem "Helper ghi `CoreSQLWriteHelper`" o 1.4). Tra ve **so ban ghi bi anh huong** (`int`), **khong phai `bool`**.

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `entity` | `TEntity` | Co | `entity is null` -> log `FailLogic` + `return 0` (`CoreSQL.cs:702-707`). Khong validate noi dung entity | — |
| `auditLog` | `AuditModel` | Khong | Khong validate; truyen xuong `SaveChangesAsync`. `null` -> `WriteDbContext` bo qua `DetectChangesAudit` (`WriteDbContext.cs:81-84`) | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`CoreSQL.cs:700`) | `default` |

**Output** — `Task<int>`.
- `entity` la `null` -> `0`, co log `FailLogic`.
- Ghi thanh cong -> so ban ghi `SaveChangesAsync` bao (thuong `1`, nhung co the lon hon neu entity co navigation keo theo ban ghi lien quan).
- `SaveChangesAsync` tra `0` -> `0` (khong co log).
- `DbUpdateConcurrencyException` -> bi bat trong `CoreSQLWriteHelper.SaveAsync`, ghi log `FailLogic` va tra `0` (xem 2.19 voi ngu canh xay ra thuc te).
- Loi DB khac (`DbUpdateException`, `SqlException`) -> exception noi len, **khong** tra `0`.

-> `0` mang nhieu nghia: "entity null", "khong co ban ghi nao duoc ghi", va "concurrency conflict".

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` — `CoreSQL.cs:700`.
2. Guard `entity is null` -> log + `return 0` — `CoreSQL.cs:702-707`.
3. `int result = 0;` — `CoreSQL.cs:709`.
4. `await using DBContextWrite createDbContext = await _dbContextWrite.Value.CreateDbContextAsync(ct)` — `CoreSQL.cs:711-712`.
5. `createDbContext.Set<TEntity>().AddAsync(entity, ct)` — `CoreSQL.cs:714-715`. **Nam ngoai** `_pipelineWrite`.
6. `CoreSQLWriteHelper.SaveAsync(createDbContext, _pipelineWrite, _logger, auditLog, ct)` — `CoreSQL.cs:717-719`. Context vua tao nen `Database.CurrentTransaction` la `null` -> luon di nhanh co `_pipelineWrite` (`CoreSQLWriteHelper.cs:100-104`).
7. `return result` — `CoreSQL.cs:721`.

**Side effect** — **Ghi DB va commit ngay** (`SaveChangesAsync` duoc goi ben trong method, khong cho UnitOfWork). Tao va dispose mot `DBContextWrite`. `WriteDbContext.SaveChangesAsync` con goi `OnBeforeSaveChanges(audit)`, `DetectChangesAudit(audit)` khi `audit != null`, va `OnAfterSaveChanges(...)` khi `result > 0` (`WriteDbContext.cs:75-94`). **Mutate `entity`**: EF Core gan khoa sinh tu dong; ngoai ra `OnBeforeSaveChanges` **chi** mutate entity implement `IBaseEntitySQL` (`WriteDbContext.cs:131-132`) va voi `EntityState.Added` se **ep `IsDeleted = false`** cung `CreatedDate`/`CreatedUser`/`CreatedUserCode`/`CreatedUserOrganization` bang `??=` (`WriteDbContext.cs:152-166`, rieng cac `??=` o `:156-159`) — khi `auditLog` la `null` cac gia tri nay lay mac dinh `Anonymous`/`AnonymousCode`/`OrganizationForISC`. Sau khi luu thanh cong, `DispatchDomainEvents` goi **`ChangeTracker.Clear()`** (`WriteDbContext.cs:433`) -> entity tro ve trang thai `Detached`. **Khong co ban ghi audit log nao duoc tao**: `DetectChangesAudit` luon tra `[]` (`WriteDbContext.cs:356`). Ghi log khi guard chan va khi concurrency conflict.

**Error handling** — `CoreSQL.cs` khong co try/catch, nhung `CoreSQLWriteHelper.SaveAsync` co `catch (DbUpdateConcurrencyException)` (`CoreSQLWriteHelper.cs:106-111`): log `FailLogic` (caller = `CreateAsync` nho `[CallerMemberName]`) va tra `0`. Cac exception khac noi len caller. `_pipelineWrite` co the retry `SaveChangesAsync` **chi** voi `SqlException` co ma thuoc `WriteSafeRetrySqlErrors` = {233, 1205, 40613, 49918, 49919, 49920} (toi da 1 lan, `SqlResiliencePolicyFactory.cs:44-52`, `:214`); `-1`, `64`, `-2` (timeout), `SocketException` va exception khong boc duoc `SqlException` **khong** duoc retry o luong ghi. Khong log exception khac. Khong rollback thu cong — `SaveChangesAsync` cua EF Core tu boc transaction ngam cho mot lan luu.

**Khi nao NEN dung** — Them mot ban ghi doc lap, khong can nam trong transaction chung voi thao tac khac, va chi can biet "da ghi may dong".

**Khi nao KHONG dung** — Khi can them entity trong **cung transaction** voi thao tac khac (method nay tu tao context rieng -> khong the tham gia transaction cua caller) — dung overload 2.16. Khi can lay lai entity sau khi ghi duoi dang gia tri tra ve (overload nay chi tra `int`; entity van duoc mutate nen caller co the doc tu bien goc). Khi can phan biet "loi nghiep vu/dau vao" voi "khong co gi thay doi" chi bang gia tri tra ve (deu la `0`).

**Gioi han**
- Khong the tham gia transaction ben ngoai.
- Sau khi luu thanh cong, `ChangeTracker.Clear()` (`WriteDbContext.cs:433`) da detach entity, roi context bi dispose khi method ket thuc -> entity **khong con duoc EF theo doi**; moi lazy loading sau do se loi.
- `AddAsync` nam ngoai pipeline; chi `SaveChangesAsync` duoc goi lai khi retry.
- Retry ghi chi cho tap loi "chac chan chua thuc thi / da rollback"; mat ket noi giua chung (`-1`, `64`) **khong** retry (co chu dich, de tranh ghi trung) nen loi nay noi thang len caller.
- Khong validate entity (khong goi FluentValidation du package co trong project).

---

### 2.16 CreateAsync(TEntity, DBContextWrite, AuditModel, CancellationToken)

**Signature** (`CoreSQL.cs:733-737`)

```csharp
public virtual async Task<(int Result, TEntity Data)> CreateAsync(
    TEntity entity,
    DBContextWrite context,
    AuditModel auditLog = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** — Them mot entity vao `DBContextWrite` **do caller cung cap** (thuong lay tu `IUnitOfWork<DBContextWrite>.Context(...)`), luu qua `CoreSQLWriteHelper.SaveAsync` tren context do va tra ve tuple `(Result, Data)`.

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `entity` | `TEntity` | Co | `entity is null` -> log + `return (Result: 0, Data: null)` (`CoreSQL.cs:741-746`) | — |
| `context` | `DBContextWrite` | Co (thuc te) | **Khong co null-check.** `null` -> `NullReferenceException` tai `CoreSQL.cs:750` | — |
| `auditLog` | `AuditModel` | Khong | Truyen thang xuong `SaveChangesAsync` | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`CoreSQL.cs:739`) | `default` |

**Output** — `Task<(int Result, TEntity Data)>`.
- `entity` la `null` -> `(Result: 0, Data: null)` — **truong hop duy nhat `Data` la `null`**.
- Luu tra `0` (khong co dong, hoac concurrency conflict da bi `SaveAsync` nuot) -> `(Result: 0, Data: entity)`.
- Luu tra `> 0` -> `(Result: result, Data: entity)` (`CoreSQL.cs:756`: `return (Result: result, Data: entity);`).
- Loi DB khac -> exception noi len.

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` — `CoreSQL.cs:739`.
2. Guard `entity is null` -> log + tra `(0, null)` — `CoreSQL.cs:741-746`.
3. `int result = 0;` — `CoreSQL.cs:748`.
4. `context.Set<TEntity>().AddAsync(entity, ct)` — `CoreSQL.cs:750` (ngoai pipeline).
5. `CoreSQLWriteHelper.SaveAsync(context, _pipelineWrite, _logger, auditLog, ct)` — `CoreSQL.cs:752-754`:
   - Neu `context.Database.CurrentTransaction != null` (transaction do caller quan ly) -> **khong retry**, goi `SaveChangesAsync` truc tiep (`CoreSQLWriteHelper.cs:94-98`).
   - Nguoc lai -> `SaveChangesAsync` trong `_pipelineWrite` (`CoreSQLWriteHelper.cs:100-104`).
6. `return (Result: result, Data: entity)` — `CoreSQL.cs:756`.

**Side effect** — **Ghi DB**: goi `SaveChangesAsync` **ngay trong method**, khong hoan cho UnitOfWork. Neu caller da mo transaction (`IUnitOfWork.CreateTransactionAsync`), du lieu duoc ghi vao transaction do nhung **chua commit** — commit van do `IUnitOfWork.CommitAsync` (`UnitOfWork/UnitOfWork.cs:70-102`). Mutate `entity` (khoa sinh tu dong, cac field `IBaseEntitySQL` do `OnBeforeSaveChanges` dat). Phat domain event qua `DispatchDomainEvents`; **khong** ghi audit log (`DetectChangesAudit` luon tra `[]` — `WriteDbContext.cs:356`). **Khong** dispose `context` (dung — context thuoc caller). Ghi log khi guard chan va khi concurrency conflict.

> [!WARNING]
> **Side effect tren state dung chung:** khi `SaveChangesAsync` tra `> 0`, `OnAfterSaveChanges` -> `DispatchDomainEvents` goi **`ChangeTracker.Clear()`** tren chinh `context` cua caller (`WriteDbContext.cs:433`) -> **toan bo entity ma caller dang cho context theo doi bi detach**, khong chi entity truyen vao method nay. Cac buoc tiep theo trong cung transaction phai tu attach/`Update` lai. Khong co tham so nao tat duoc hanh vi nay.

**Error handling** — `DbUpdateConcurrencyException` bi bat trong `SaveAsync` -> log + `Result: 0` (tuple van co `Data: entity`). Cac exception khac noi len caller. Khi context nam trong transaction cua caller: **khong retry** (xu ly dung rui ro "retry sau khi transaction bi abort" ma ban truoc con de ngo). Khi khong co transaction: `_pipelineWrite` retry theo `WriteSafeRetrySqlErrors` (xem 2.15). Khong rollback (thuoc trach nhiem caller / `IUnitOfWork.CommitAsync` von tu rollback khi commit loi — `UnitOfWork/UnitOfWork.cs:82-101`).

**Khi nao NEN dung** — Them entity nhu mot buoc trong transaction nghiep vu nhieu bang, dung chung `DBContextWrite` tu `IUnitOfWork`; khi can ca so dong va entity (da co khoa sinh) trong mot lan tra ve.

**Khi nao KHONG dung** — Khi muon **hoan** `SaveChanges` cho toi luc commit (method nay luon `SaveChanges` ngay -> moi lan goi la mot round-trip DB va mot lan `ChangeTracker.Clear()` tren context dung chung). Khi caller can giu tracking cho cac entity khac tren cung `context`. Khi khong co `DBContextWrite` san — dung 2.15. Khi caller co the truyen `null` cho `context`. Khi can **dung transaction cua caller bi huy** khi co concurrency conflict: `Result: 0` khong nem loi nen caller phai tu kiem tra `Result` va quyet dinh rollback.

**Gioi han**
- `context` khong duoc null-check.
- `SaveChangesAsync` duoc goi ngay -> **khong** phai mau "UnitOfWork thuan".
- `Result: 0` cung `Data != null` khien caller kho dung `Result` lam co thanh cong; `Data` chi `null` khi guard chan.
- Concurrency conflict bi doi thanh `Result: 0` + log muc `Information` (`FailLogic`): trong transaction nhieu buoc, neu caller bo qua `Result` thi se tiep tuc va co the commit mot phan.
- `ChangeTracker.Clear()` chay tren context cua caller sau moi lan luu thanh cong (`WriteDbContext.cs:433`).

---

### 2.17 CreateAsync(IEnumerable&lt;TEntity&gt;, AuditModel, CancellationToken)

**Signature** (`CoreSQL.cs:767-770`)

```csharp
public virtual async Task<int> CreateAsync(
    IEnumerable<TEntity> entities,
    AuditModel auditLog = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** — Them **nhieu** entity: tu tao `DBContextWrite`, `AddRangeAsync`, luu qua `CoreSQLWriteHelper.SaveAsync`, tra ve so ban ghi bi anh huong.

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `entities` | `IEnumerable<TEntity>` | Co | Duoc **materialize 1 lan** o dau ham: `entities = entities as IReadOnlyCollection<TEntity> ?? entities?.ToList()` (`CoreSQL.cs:774`). Sau do `entities.IsNullOrEmpty()` -> log `FailLogic` + `return 0` (`CoreSQL.cs:776-781`). Extension xu ly duoc `null` (`Helpers/CollectionHelpers.cs:16-19`). **Khong** kiem tra phan tu `null` ben trong | — |
| `auditLog` | `AuditModel` | Khong | Truyen thang xuong `SaveChangesAsync` | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`CoreSQL.cs:772`) | `default` |

**Output** — `Task<int>`; `0` khi `entities` null/rong (co log), khi `SaveChangesAsync` tra `0`, hoac khi concurrency conflict (co log); nguoc lai la so ban ghi bi anh huong. Loi khac -> exception.

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` — `CoreSQL.cs:772`.
2. Materialize `entities` — `CoreSQL.cs:774`.
3. Guard `entities.IsNullOrEmpty()` -> log + `return 0` — `CoreSQL.cs:776-781`.
4. Tao `DBContextWrite` (`await using`) — `CoreSQL.cs:785-786`.
5. `Set<TEntity>().AddRangeAsync(entities, ct)` — `CoreSQL.cs:788-789` (ngoai pipeline).
6. `CoreSQLWriteHelper.SaveAsync(createDbContext, _pipelineWrite, _logger, auditLog, ct)` — `CoreSQL.cs:791-793`.
7. `return result` — `CoreSQL.cs:795`.

**Side effect** — Ghi DB va commit ngay. Tao/dispose `DBContextWrite`. Mutate tung entity trong `entities` (khoa sinh tu dong; cac field `IBaseEntitySQL` do `OnBeforeSaveChanges` dat, gom viec ep `IsDeleted = false`). Phat domain event; **khong** ghi audit log (`WriteDbContext.cs:356`). `ChangeTracker.Clear()` sau khi luu thanh cong (`WriteDbContext.cs:433`). **Khong con enumerate nhieu lan**: neu `entities` da la `IReadOnlyCollection<TEntity>` (vd `List<T>`, mang) thi dung nguyen; neu khong thi `ToList()` dung 1 lan va cac buoc sau dung ban list nay. Ghi log khi guard chan va khi concurrency conflict.

**Error handling** — `DbUpdateConcurrencyException` -> log + `0` (trong `SaveAsync`); exception khac noi len sau retry cua `_pipelineWrite` (chi `WriteSafeRetrySqlErrors`).

**Khi nao NEN dung** — Them mot lo ban ghi doc lap, kich thuoc vua phai, khong can transaction chung voi thao tac khac. Chap nhan duoc `IEnumerable` lazy (se duoc materialize).

**Khi nao KHONG dung** — Khi lo rat lon: EF Core `AddRangeAsync` + `SaveChanges` sinh nhieu cau `INSERT` trong mot transaction, **khong** co bulk copy — hieu nang kem va transaction dai; materialize lazy sequence cung nap het vao RAM. Khi can transaction chung — dung 2.18.

**Gioi han**
- Khong co gioi han/batching kich thuoc lo trong code.
- Khong dung `SqlBulkCopy`; chi EF Core `AddRangeAsync`.
- Khong kiem tra phan tu `null` ben trong tap.
- Khong the tham gia transaction ben ngoai.
- Bien `entities` nhan vao bi **gan lai** (tham so cuc bo) thanh ban materialize; caller giu tham chieu `IEnumerable` goc khong bi doi.

---

### 2.18 CreateAsync(IEnumerable&lt;TEntity&gt;, DBContextWrite, AuditModel, CancellationToken)

**Signature** (`CoreSQL.cs:807-811`)

```csharp
public virtual async Task<(int Result, IEnumerable<TEntity> Data)> CreateAsync(
    IEnumerable<TEntity> entities,
    DBContextWrite context,
    AuditModel auditLog = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** — Them nhieu entity vao `DBContextWrite` cua caller, luu qua `CoreSQLWriteHelper.SaveAsync`, tra tuple `(Result, Data)`.

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `entities` | `IEnumerable<TEntity>` | Co | Materialize 1 lan (`CoreSQL.cs:815`), roi `entities.IsNullOrEmpty()` -> log + `return (Result: 0, Data: null)` (`CoreSQL.cs:817-822`) | — |
| `context` | `DBContextWrite` | Co (thuc te) | **Khong co null-check** -> `NullReferenceException` tai `CoreSQL.cs:826` | — |
| `auditLog` | `AuditModel` | Khong | Truyen xuong `SaveChangesAsync` | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`CoreSQL.cs:813`) | `default` |

**Output** — `Task<(int Result, IEnumerable<TEntity> Data)>`.
- `entities` null/rong -> `(Result: 0, Data: null)`.
- Luu tra `0` (hoac concurrency conflict) -> `(Result: 0, Data: entities)`.
- `> 0` -> `(Result: result, Data: entities)` (`CoreSQL.cs:833`).
- `Data` luon la **list da materialize** (chinh tham chieu duoc dung de `AddRangeAsync`), khong phai `IEnumerable` goc neu `IEnumerable` goc la lazy.
- Loi khac -> exception.

> [!NOTE]
> Code cu dung ternary/`switch (result is 0)` du thua cho viec tra tuple; hien tai ca 4 overload tuple dung truc tiep `return (Result: result, Data: ...)` (`CoreSQL.cs:756`, `:833`, `:906`, `:981`). Khong con diem khong nhat quan ve style.

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` — `CoreSQL.cs:813`.
2. Materialize `entities` — `CoreSQL.cs:815`.
3. Guard `entities.IsNullOrEmpty()` -> log + `(0, null)` — `CoreSQL.cs:817-822`.
4. `context.Set<TEntity>().AddRangeAsync(entities, ct)` — `CoreSQL.cs:826-827` (ngoai pipeline).
5. `CoreSQLWriteHelper.SaveAsync(context, _pipelineWrite, _logger, auditLog, ct)` — `CoreSQL.cs:829-831` (khong retry neu `context.Database.CurrentTransaction != null`).
6. `return (Result: result, Data: entities)` — `CoreSQL.cs:833`.

**Side effect** — Ghi DB (`SaveChangesAsync` ngay trong method, chua commit transaction neu caller dang mo transaction). Mutate cac entity (khoa sinh tu dong + field `IBaseEntitySQL`). Phat domain event; **khong** ghi audit log (`WriteDbContext.cs:356`). **Goi `ChangeTracker.Clear()` tren `context` cua caller** khi luu thanh cong (`WriteDbContext.cs:433`) -> detach moi entity dang duoc context do theo doi. Khong enumerate nhieu lan. Khong dispose `context`.

**Error handling** — `DbUpdateConcurrencyException` -> log + `Result: 0`; exception khac noi len. Trong transaction cua caller khong retry; ngoai transaction retry theo `WriteSafeRetrySqlErrors`.

**Khi nao NEN dung** — Them mot lo entity nhu mot buoc trong transaction nghiep vu dung chung context tu `IUnitOfWork`.

**Khi nao KHONG dung** — Khi lo rat lon (khong batching, khong bulk copy, transaction dai). Khi muon hoan `SaveChanges` toi luc commit.

**Gioi han** — `context` khong null-check; khong batching; `Result: 0` khong phan biet duoc "ghi 0 dong" voi concurrency conflict (chi phan biet qua log); `Data` chi `null` khi guard chan.

---

### 2.19 UpdateAsync(TEntity, AuditModel, CancellationToken)

**Signature** (`CoreSQL.cs:846-849`)

```csharp
public virtual async Task<int> UpdateAsync(
    TEntity entity,
    AuditModel auditLog = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** — Cap nhat mot entity: tu tao `DBContextWrite`, goi `CoreSQLWriteHelper.ApplyUpdate(createDbContext, entity)` (danh dau `Modified` toan bo, **tru cac cot `Created*`**), roi luu qua `CoreSQLWriteHelper.SaveAsync`. Tra ve so ban ghi bi anh huong.

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `entity` | `TEntity` | Co | `entity is null` -> log `FailLogic` + `return 0` (`CoreSQL.cs:853-858`). **Khong** kiem tra entity co khoa chinh hop le | — |
| `auditLog` | `AuditModel` | Khong | Truyen xuong `SaveChangesAsync` | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`CoreSQL.cs:851`) | `default` |

**Output** — `Task<int>`; `0` khi `entity` null (co log), `SaveChangesAsync` tra `0`, hoac **concurrency conflict** (ban ghi khong ton tai/da bi sua boi phien khac/RowVersion lech — co log); nguoc lai so ban ghi cap nhat. Loi khac -> exception.

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` — `CoreSQL.cs:851`.
2. Guard `entity is null` -> log + `return 0` — `CoreSQL.cs:853-858`.
3. Tao `DBContextWrite` (`await using`) — `CoreSQL.cs:862-863`.
4. `CoreSQLWriteHelper.ApplyUpdate(createDbContext, entity)` — `CoreSQL.cs:865` (ngoai pipeline). Ben trong: `context.Set<TEntity>().Update(entity)` roi voi moi cot trong `CreationColumns` (`CreatedUser`, `CreatedDate`, `CreatedUserCode`, `CreatedUserOrganization`, `CreatedUserRegionId`, `CreatedUserLocationId`, `CreatedUserBranchId`) ma `entry.Metadata.FindProperty(column)` khac `null` thi `entry.Property(column).IsModified = false` (`CoreSQLWriteHelper.cs:36-47`, danh sach cot `:21-30`).
5. `CoreSQLWriteHelper.SaveAsync(createDbContext, _pipelineWrite, _logger, auditLog, ct)` — `CoreSQL.cs:867-869`.
6. `return result` — `CoreSQL.cs:871`.

**Side effect** — **Ghi DB va commit ngay.** `Update` danh dau **toan bo** property la `Modified` **ngoai tru** cac cot `Created*` ton tai trong model -> cau `UPDATE` ghi tat ca cot con lai, **giu nguyen** gia tri `Created*` trong DB (khong bi ghi de bang `null`/`default` du entity truyen vao thieu). Entity khong co cot nao trong danh sach nay thi `ApplyUpdate` hanh xu nhu `Update` thuong. Tao/dispose `DBContextWrite`. Mutate entity: `OnBeforeSaveChanges` chi set `ModifiedDate`/`ModifiedUser`/`ModifiedUserCode`/`ModifiedUserOrganization` khi `entry.State` la `Modified`/`Detached` **va `audit is not null`** (`WriteDbContext.cs:168-180`) -> voi `auditLog = null` thi **khong field audit nao duoc cap nhat**. Phat domain event; **khong** ghi audit log (`WriteDbContext.cs:356`). `ChangeTracker.Clear()` sau khi luu thanh cong (`WriteDbContext.cs:433`). Ghi log khi guard chan va khi concurrency conflict.

**Error handling** — `DbUpdateConcurrencyException` **khong con noi len**: bi bat trong `CoreSQLWriteHelper.SaveAsync` (`CoreSQLWriteHelper.cs:106-111`), ghi log `FailLogic` ("concurrency conflict...") va tra `0`. `DbUpdateException`/`SqlException` van noi len; `_pipelineWrite` chi retry `WriteSafeRetrySqlErrors`.

**Khi nao NEN dung** — Cap nhat toan bo mot entity da co du gia tri (ke ca cot khong doi), doc lap, khong can transaction chung. An toan hon truoc ve cot `Created*` khi entity duoc map tu DTO thieu cac cot do.

**Khi nao KHONG dung** — Khi chi muon cap nhat vai cot (van ghi tat ca cot khac `Created*` — nguy co ghi de gia tri nguoi khac vua sua, hoac ghi de bang `null`/`default` cho cot khong thuoc `Created*` neu entity thieu du lieu). Khi **can phan biet** "ban ghi khong ton tai/bi sua boi nguoi khac" voi "khong co thay doi": `0` khong noi duoc, chi co log. Khi can transaction chung — dung 2.20. Khi can soft delete — **class nay khong co API xoa**; soft delete phai set co `IsDeleted` roi goi `UpdateAsync`.

**Gioi han**
- Full-row update tru `Created*`; khong partial update cho cac cot con lai.
- Khong kiem tra entity co ton tai trong DB; khi khong ton tai (0 dong) -> concurrency conflict -> `0` + log.
- Khong the tham gia transaction ben ngoai.
- `Update` (qua `ApplyUpdate`) la API dong bo, nam ngoai pipeline.
- Khong co co che tra ve nguyen nhan concurrency cho caller (chi `0` va log muc `Information`).
- Goi **khong** truyen `auditLog` -> `Modified*` **khong** duoc gan (`WriteDbContext.cs:168-180`). Day la bay de mac vi tham so co default `null`.
- Neu muon thuc su **ghi de** cot `Created*` (vi du migrate du lieu) thi ham nay khong cho phep — phai dung cach khac (vi du raw SQL qua `IsExecuteNonQueryAsync`).

---

### 2.20 UpdateAsync(TEntity, DBContextWrite, AuditModel, CancellationToken)

**Signature** (`CoreSQL.cs:883-887`)

```csharp
public virtual async Task<(int Result, TEntity Data)> UpdateAsync(
    TEntity entity,
    DBContextWrite context,
    AuditModel auditLog = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** — Cap nhat mot entity tren `DBContextWrite` cua caller (qua `CoreSQLWriteHelper.ApplyUpdate`) va tra tuple `(Result, Data)`.

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `entity` | `TEntity` | Co | `entity is null` -> log + `return (Result: 0, Data: null)` (`CoreSQL.cs:891-896`) | — |
| `context` | `DBContextWrite` | Co (thuc te) | **Khong co null-check** -> `NullReferenceException` tai `CoreSQL.cs:900` (ben trong `ApplyUpdate`) | — |
| `auditLog` | `AuditModel` | Khong | Truyen xuong `SaveChangesAsync` | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`CoreSQL.cs:889`) | `default` |

**Output** — `Task<(int Result, TEntity Data)>`.
- `entity` null -> `(Result: 0, Data: null)`.
- Luu tra `0` hoac concurrency conflict -> `(Result: 0, Data: entity)`.
- `> 0` -> `(Result: result, Data: entity)` (`CoreSQL.cs:906`).
- Loi khac -> exception.

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` — `CoreSQL.cs:889`.
2. Guard `entity is null` -> log + `(0, null)` — `CoreSQL.cs:891-896`.
3. `CoreSQLWriteHelper.ApplyUpdate(context, entity)` — `CoreSQL.cs:900` (ngoai pipeline; giu nguyen cot `Created*` nhu 2.19).
4. `CoreSQLWriteHelper.SaveAsync(context, _pipelineWrite, _logger, auditLog, ct)` — `CoreSQL.cs:902-904` (khong retry neu `context.Database.CurrentTransaction != null`).
5. `return (Result: result, Data: entity)` — `CoreSQL.cs:906`.

**Side effect** — Ghi DB (`SaveChangesAsync` ngay, chua commit transaction cua caller). Full-row update tru `Created*` nhu 2.19. Mutate entity (chi khi truyen `auditLog` thi cac field `Modified*` moi duoc set — `WriteDbContext.cs:168-180`). Phat domain event; **khong** ghi audit log (`WriteDbContext.cs:356`). **Goi `ChangeTracker.Clear()` tren `context` cua caller** khi luu thanh cong (`WriteDbContext.cs:433`). Khong dispose `context`.

**Error handling** — `DbUpdateConcurrencyException` bi bat -> log + `Result: 0`; `DbUpdateException` va exception khac noi len caller. Trong transaction cua caller khong retry.

**Khi nao NEN dung** — Cap nhat entity nhu mot buoc trong transaction nghiep vu dung chung context.

**Khi nao KHONG dung** — Khi entity da duoc context nay **tracking** voi cung khoa: `Update` tren mot instance khac cung khoa se gay `InvalidOperationException`. Khi chi muon partial update. Khi muon hoan `SaveChanges`. Khi caller khong kiem tra `Result` ma van can dung transaction khi bi concurrency conflict (conflict khong nem exception nua).

**Gioi han** — `context` khong null-check; full-row update tru `Created*`; `Result: 0` khong phan biet "0 dong" voi concurrency conflict (chi qua log); retry bi vo hieu hoa khi nam trong transaction cua caller (chu dich).

---

### 2.21 UpdateAsync(IEnumerable&lt;TEntity&gt;, AuditModel, CancellationToken)

**Signature** (`CoreSQL.cs:917-920`)

```csharp
public virtual async Task<int> UpdateAsync(
    IEnumerable<TEntity> entities,
    AuditModel auditLog = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** — Cap nhat nhieu entity: tu tao `DBContextWrite`, `CoreSQLWriteHelper.ApplyUpdateRange(createDbContext, entities)`, luu qua `CoreSQLWriteHelper.SaveAsync`, tra ve so ban ghi bi anh huong.

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `entities` | `IEnumerable<TEntity>` | Co | Materialize 1 lan (`CoreSQL.cs:924`), roi `entities.IsNullOrEmpty()` -> log `FailLogic` + `return 0` (`CoreSQL.cs:926-931`) | — |
| `auditLog` | `AuditModel` | Khong | Truyen xuong `SaveChangesAsync` | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`CoreSQL.cs:922`) | `default` |

**Output** — `Task<int>`; `0` khi `entities` null/rong (co log), `SaveChangesAsync` tra `0`, hoac concurrency conflict (co log); nguoc lai so ban ghi cap nhat. Loi khac -> exception.

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` — `CoreSQL.cs:922`.
2. Materialize `entities` — `CoreSQL.cs:924`.
3. Guard `entities.IsNullOrEmpty()` -> log + `return 0` — `CoreSQL.cs:926-931`.
4. Tao `DBContextWrite` (`await using`) — `CoreSQL.cs:935-936`.
5. `CoreSQLWriteHelper.ApplyUpdateRange(createDbContext, entities)` — `CoreSQL.cs:938` (dong bo, ngoai pipeline). Ben trong lap qua tung entity goi `ApplyUpdate` (`CoreSQLWriteHelper.cs:53-59`) -> moi entity duoc giu nguyen cac cot `Created*`.
6. `CoreSQLWriteHelper.SaveAsync(createDbContext, _pipelineWrite, _logger, auditLog, ct)` — `CoreSQL.cs:940-942`.
7. `return result` — `CoreSQL.cs:944`.

**Side effect** — Ghi DB va commit ngay. Full-row update (tru `Created*`) cho **moi** entity. Tao/dispose `DBContextWrite`. Mutate cac entity (`Modified*` chi duoc set khi `auditLog` khac `null` — `WriteDbContext.cs:168-180`). Phat domain event; **khong** ghi audit log (`WriteDbContext.cs:356`). `ChangeTracker.Clear()` sau khi luu thanh cong. Khong enumerate nhieu lan nho materialize.

**Error handling** — `DbUpdateConcurrencyException` khi mot trong cac ban ghi khong ton tai/da bi sua -> `SaveAsync` log + tra `0` va **toan bo lo khong duoc ghi** (mot `SaveChanges` = mot transaction); khong con nem ra caller. Exception khac noi len sau retry `WriteSafeRetrySqlErrors`.

**Khi nao NEN dung** — Cap nhat mot lo entity da co day du gia tri, doc lap voi transaction khac, lo nho/vua.

**Khi nao KHONG dung** — Khi can partial update. Khi lo lon (khong batching, khong bulk update, transaction dai, moi entity mot cau `UPDATE`). Khi can "cap nhat duoc bao nhieu thi cap nhat" — mot ban ghi loi lam ca lo that bai (tra `0`).

**Gioi han** — Full-row update tru `Created*`; khong batching; khong kiem tra phan tu `null`; khong the tham gia transaction ben ngoai; khong co `ExecuteUpdate` (set-based update); `0` khong cho biet ban ghi nao bi conflict.

---

### 2.22 UpdateAsync(IEnumerable&lt;TEntity&gt;, DBContextWrite, AuditModel, CancellationToken)

**Signature** (`CoreSQL.cs:956-960`)

```csharp
public virtual async Task<(int Result, IEnumerable<TEntity> Data)> UpdateAsync(
    IEnumerable<TEntity> entities,
    DBContextWrite context,
    AuditModel auditLog = null,
    CancellationToken cancellationToken = default)
```

**Muc dich** — Cap nhat nhieu entity tren `DBContextWrite` cua caller (qua `ApplyUpdateRange`) va tra tuple `(Result, Data)`.

**Input hop le**

| Tham so | Kieu | Bat buoc | Rang buoc / Validate trong code | Gia tri mac dinh |
|---|---|---|---|---|
| `entities` | `IEnumerable<TEntity>` | Co | Materialize 1 lan (`CoreSQL.cs:964`), roi `entities.IsNullOrEmpty()` -> log + `return (Result: 0, Data: null)` (`CoreSQL.cs:966-971`) | — |
| `context` | `DBContextWrite` | Co (thuc te) | **Khong co null-check** -> `NullReferenceException` tai `CoreSQL.cs:975` (ben trong `ApplyUpdateRange`) | — |
| `auditLog` | `AuditModel` | Khong | Truyen xuong `SaveChangesAsync` | `null` |
| `cancellationToken` | `CancellationToken` | Khong | `ThrowIfCancellationRequested()` (`CoreSQL.cs:962`) | `default` |

**Output** — `Task<(int Result, IEnumerable<TEntity> Data)>`.
- `entities` null/rong -> `(Result: 0, Data: null)`.
- Luu tra `0` hoac concurrency conflict -> `(Result: 0, Data: entities)`.
- `> 0` -> `(Result: result, Data: entities)` (`CoreSQL.cs:981`); `Data` la list da materialize.
- Loi khac -> exception.

**Dieu kien xu ly**
1. `ThrowIfCancellationRequested()` — `CoreSQL.cs:962`.
2. Materialize `entities` — `CoreSQL.cs:964`.
3. Guard `entities.IsNullOrEmpty()` -> log + `(0, null)` — `CoreSQL.cs:966-971`.
4. `CoreSQLWriteHelper.ApplyUpdateRange(context, entities)` — `CoreSQL.cs:975` (ngoai pipeline).
5. `CoreSQLWriteHelper.SaveAsync(context, _pipelineWrite, _logger, auditLog, ct)` — `CoreSQL.cs:977-979` (khong retry neu `context.Database.CurrentTransaction != null`).
6. `return (Result: result, Data: entities)` — `CoreSQL.cs:981`.

**Side effect** — Ghi DB (`SaveChangesAsync` ngay, chua commit transaction cua caller). Full-row update tru `Created*` cho moi entity. Mutate cac entity (`Modified*` chi khi `auditLog` khac `null`). Phat domain event; **khong** ghi audit log (`WriteDbContext.cs:356`). **Goi `ChangeTracker.Clear()` tren `context` cua caller** khi luu thanh cong (`WriteDbContext.cs:433`). Khong enumerate nhieu lan. Khong dispose `context`.

**Error handling** — `DbUpdateConcurrencyException` bi bat -> log + `Result: 0` (mot ban ghi loi -> ca lo khong duoc ghi); exception khac noi len. Trong transaction cua caller khong retry.

**Khi nao NEN dung** — Cap nhat lo entity nhu mot buoc trong transaction nghiep vu dung chung context tu `IUnitOfWork`.

**Khi nao KHONG dung** — Khi trong lo co entity ma context dang tracking instance khac cung khoa (`InvalidOperationException`). Khi can partial update hoac set-based update. Khi lo lon.

**Gioi han** — `context` khong null-check; full-row update tru `Created*`; khong batching; `Result: 0` khong phan biet duoc cac tinh huong (concurrency conflict chi thay qua log); `Data` chi `null` khi guard chan.

---

## 3. Van de da biet

> [!NOTE]
> Cac dong danh dau **[DA GIAI QUYET]** la van de tung ton tai o phien ban tai lieu truoc nhung code hien tai da khac; giu lai so thu tu de cac tham chieu cheo kieu "muc 3 #27/#28/#30" khong bi lech. Cac dong **[MOI]** o cuoi bang (#33 tro di) la van de phat sinh tu thay doi gan day.

| # | Van de | Vi tri | Anh huong |
|---|---|---|---|
| 1 | `FindAllWithScriptAsync` tra **`null`** khi `scriptSQLQuery` rong, trong khi `FindAllAsync`, `FindAllAsync<TDto>`, `FindAllSortDeletedAsync`, `FindAllSortDeletedAsync<TDto>` deu tra `[]` (nhanh khong `selector`) | `CoreSQL.cs:129` so voi `CoreSQL.cs:557`, `:601`, `:644`, `:684` | Khong nhat quan trong cung mot class. Caller `foreach`/`.Count()` truc tiep tren ket qua se gap `NullReferenceException` |
| 2 | `scriptSQLQuery` cua ca 4 method raw SQL chi duoc kiem tra rong, **khong kiem tra noi dung** | `CoreSQL.cs:75`, `:125`, `:175`, `:228` | **Nguy co SQL injection** neu caller noi chuoi tu input ben ngoai. `DynamicParameters` chi bao ve phan gia tri, khong bao ve phan cau lenh |
| 3 | `IsExecuteNonQueryAsync` **khong null-check** `context` va `transaction` | `CoreSQL.cs:217-246` (`context.ExecuteAsync` tai `:236`) | `null` context -> `NullReferenceException` thay vi loi nghiep vu ro rang; khong co log |
| 4 | **[DA GIAI QUYET]** `IsExecuteNonQueryAsync` truoc day khong truyen `cancellationToken` xuong Dapper. Hien tai token duoc dua vao `CommandDefinition(... cancellationToken: cancellationToken)` | `CoreSQL.cs:236-243` | Cau lenh ghi dang chay co the bi huy qua token. Van **khong** qua Polly (xem #5) |
| 5 | `IsExecuteNonQueryAsync` la method duy nhat **khong duoc boc Polly pipeline** (co chu dich: chay trong transaction cua caller, retry rieng cau lenh se sai ngu canh) | `CoreSQL.cs:236` (so voi 13 lan `_pipelineRead.ExecuteAsync`, va 8 lan truyen `_pipelineWrite` vao `CoreSQLWriteHelper.SaveAsync`) | Khong co retry/circuit breaker cho duong ghi raw SQL; hanh vi resilience khong dong nhat trong class |
| 6 | XML doc cua `IsExecuteNonQueryAsync` mo ta `context` la "Đối tượng DbContext" nhung kieu that la `DbConnection`; thu tu tham so trong doc cua interface khac thu tu that; XML doc cua interface con ghi "ket qua > 0" trong khi code hien la `!= 0` | `CoreSQL.cs:210`, `ICoreSQL.cs:69-72`, `ICoreSQL.cs:76` (XML doc cua `CoreSQL.cs:215` da cap nhat dung) | Tai lieu mau thuan code. Theo nguyen tac Source Code > Documentation, kieu dung la `DbConnection`, thu tu dung la `(scriptSQLQuery, context, transaction, parameters, ...)` va dieu kien true la `rowsAffected != 0` |
| 7 | `SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;` duoc ghep **cung** vao script khi `commandType == CommandType.Text` | `CoreSQL.cs:82-90`, `:132-140`, `:182-190` | Moi truy van doc raw SQL dang Text deu la **dirty read**; caller khong co tham so nao de tat |
| 8 | **[DA GIAI QUYET]** Ternary `result is 0 ? ... : ...` va `switch (result is 0)` du thua o cac overload tuple. Hien tai ca 4 overload deu `return (Result: result, Data: ...)` | `CoreSQL.cs:756`, `:833`, `:906`, `:981` | Khong con code du thua hay hai style khac nhau |
| 9 | Cac overload `CreateAsync`/`UpdateAsync` nhan `DBContextWrite context` van **tu luu (`SaveChangesAsync`)** ngay trong method (qua `CoreSQLWriteHelper.SaveAsync`) | `CoreSQL.cs:752-754`, `:829-831`, `:902-904`, `:977-979` | Khong phai mau UnitOfWork thuan: khong gom nhieu thay doi vao mot lan luu; moi lan goi la mot round-trip. Viec commit transaction van do `IUnitOfWork.CommitAsync` (`UnitOfWork/UnitOfWork.cs:70`) |
| 10 | **[GIAI QUYET MOT PHAN]** Truoc day `_pipelineWrite` retry `SaveChangesAsync` ma khong kiem tra transaction cua caller. Hien tai `SaveAsync` kiem tra `context.Database.CurrentTransaction != null` va neu co thi **khong retry**, goi `SaveChangesAsync` truc tiep. Chi nhan dien transaction ma EF Core quan ly (`Database.CurrentTransaction`); tai lieu nay khong xac minh duoc hanh vi voi cac dang transaction khac (vi du ambient) tu source | `CoreSQLWriteHelper.cs:94-98` (nhanh co transaction), `:100-104` (nhanh co pipeline); duoc goi tu `CoreSQL.cs:717-719`, `:752-754`, `:791-793`, `:829-831`, `:867-869`, `:902-904`, `:940-942`, `:977-979` | Trong transaction cua caller, deadlock (`1205`) hay loi khac se noi len ngay thay vi bi retry sai ngu canh. Mat tinh nang retry cho cac lenh ghi trong transaction (co chu dich) |
| 11 | `CreateAsync`/`UpdateAsync` tra **`int`** (so ban ghi) chu khong phai `bool`; gia tri `0` mang nhieu nghia: guard chan, `SaveChanges` tra 0, hoac concurrency conflict (xem #33) | `CoreSQL.cs:707` & `:721`; `:781` & `:795`; `:858` & `:871`; `:931` & `:944` | Caller khong phan biet duoc "dau vao khong hop le" voi "khong co gi thay doi" voi "concurrency conflict" neu chi nhin gia tri tra ve. O cac overload tuple (`:746`/`:756`, `:822`/`:833`, `:896`/`:906`, `:971`/`:981`) chi co `Data is null` moi cho biet guard da chan |
| 12 | Ten property soft delete **hardcode** `"IsDeleted"` o nhom `*SortDeletedAsync` va bat buoc kieu `bool` khong nullable (`EF.Property<bool>`). Rieng `FindByIdAsync` dung `CoreSQLWriteHelper.IsSoftDeleted` (cung hardcode `"IsDeleted"`, `CoreSQLWriteHelper.cs:15`) nhung **khoan dung**: entity khong co cot `IsDeleted` thi bo qua, khong loi | `CoreSQL.cs:27`, dung tai `:317`, `:368`, `:419`, `:541`, `:588`; `CoreSQLWriteHelper.cs:65-71` | Entity khong co property nay -> nhom `*SortDeletedAsync` loi luc EF translate (chi phat hien khi chay). Khong cau hinh duoc ten cot khac. Hanh vi giua `FindByIdAsync` (bo qua) va `*SortDeletedAsync` (loi) khac nhau |
| 13 | Nhom `*SortDeletedAsync` co chu "Sort" nhung chu "Sort" ban dau chi mang nghia loc theo trang thai deleted. **[GIAI QUYET MOT PHAN]** Hien tai ca nhom `FindOne*`/`FindAll*` (EF) co tham so `sorting` (`SortBuilder`) nen co the sap xep; ten method van co the gay hieu nham ve muc dich (chu "Sort" thuc chat chi loc theo trang thai deleted) | `CoreSQL.cs:300`, `:351`, `:403`, `:524`, `:571` | Khi caller khong truyen `sorting` (hoac toan ten sai) thi van **khong co `OrderBy`** -> `FirstOrDefaultAsync` tra ban ghi khong xac dinh khi nhieu dong khop (xem #35) |
| 14 | **Khong co API xoa nao** trong class (khong `Delete`/`Remove`/`RemoveRange`/`ExecuteDelete`) | Toan bo `CoreSQL.cs` | Hard delete phai lam qua `IsExecuteNonQueryAsync` (raw SQL, khong qua `OnBeforeSaveChanges`, khong phat domain event); soft delete phai tu set co `IsDeleted` roi goi `UpdateAsync` |
| 15 | **Khong co phan trang (`Skip`/`Take`), `Count`/`Any`, `Include`** trong bat ky method EF Core nao (da co sap xep, xem #13) | `CoreSQL.cs:524-685` (nhom `FindAll*`) | `FindAllAsync(null)` sinh query quet toan bang, nap het vao RAM. Khong co cach gioi han so dong o lop nay |
| 16 | **[GIAI QUYET MOT PHAN]** Overload cu `FindOneSortDeletedAsync<TDto>(filters, Func<IQueryable,IOrderedQueryable> sorting, isDeleted, selector, ct)` van **khong co trong `ICoreSQL`**. Tuy nhien overload 2.6 (co trong `ICoreSQL`) da co `sorting` (`SortBuilder`) va `selector` | `CoreSQL.cs:351` vs `ICoreSQL.cs:106-111` | Phan lon nhu cau sap xep/chieu cot dung duoc qua interface. Chi sap xep bang bieu thuc LINQ tuy y (bieu thuc tinh toan, thuoc tinh long nhau) moi con phai goi truc tiep tren class va khong mock duoc qua interface |
| 17 | Overload cu `FindOneSortDeletedAsync<TDto>(..., Func<IQueryable,...> sorting, ...)` khong kiem tra `sorting(query)` tra `null` | `CoreSQL.cs:375-380` | Neu delegate `sorting` tra `null` -> `NullReferenceException` tai `query.AsNoTracking()` (`:380`). Khong anh huong cac overload dung `SortBuilder` (`Resolve` xu ly `null` an toan) |
| 18 | `ProjectTo` dung `Activator.CreateInstance` + reflection, **nuot loi**; va **hai overload xu ly loi khac nhau**. Chi con anh huong khi **khong truyen `selector`** (truyen `selector` thi di duong `Select(selector)` cua EF Core, khong qua `ProjectTo`) | Overload 1 phan tu: `Extensions/ProjectToExtensions.cs:29`, `:56-59`. Overload danh sach: `:90-123` (`Activator.CreateInstance<TDto>()` o `:92` nam **trong** `try`) | Loi map mot property bi nuot lang le (chi log console). `TDto` khong co ctor public khong tham so: overload **1 phan tu** nem exception ra caller (`:29` nam ngoai `try`), con overload **danh sach** thi phan tu bi loai khoi ket qua, `FindAll*Async<TDto>` tra ve danh sach thieu hoac `[]` ma **khong co loi nao noi len**. Reflection khong cache -> chi phi CPU cao tren tap lon. Khuyen nghi: dung `selector` khi co the |
| 19 | `FindByIdAsync` chi ho tro khoa chinh **mot cot** (`keyValues: [id]`). **[DA GIAI QUYET]** phan "khong ap filter `IsDeleted`": hien tai ban ghi soft delete tra `null` | `CoreSQL.cs:274` (`FindAsync`), `:282-286` (loc soft delete) | Entity co composite key khong dung duoc. Ban ghi `IsDeleted = true` tra `null`; entity khong co cot `IsDeleted` van tra binh thuong. Khong co tham so de lay chu dong ban ghi da xoa mem theo id |
| 20 | **[DA GIAI QUYET]** Cac overload `IEnumerable<TEntity>` tung enumerate tap dau vao nhieu lan. Hien tai moi overload materialize 1 lan o dau ham: `entities = entities as IReadOnlyCollection<TEntity> ?? entities?.ToList()` | `CoreSQL.cs:774`, `:815`, `:924`, `:964` | `IEnumerable` lazy/one-shot khong con gay loi hay mat du lieu; `Data` tra ve la list da materialize. Chi phi: lazy sequence bi nap het vao RAM |
| 21 | **[DA SUA]** Truoc day khang dinh "khong co `try`/`catch` nao". Hien tai `CoreSQL.cs` van **khong co** `catch`, nhung luong ghi di qua `CoreSQLWriteHelper.SaveAsync` co `catch (DbUpdateConcurrencyException)` | `CoreSQL.cs` (grep `catch` = 0); `CoreSQLWriteHelper.cs:106-111` | Moi exception con lai (ke ca toan bo luong doc va raw SQL) van noi len caller va **khong duoc ghi log** o lop repository. `_logger` duoc dung cho guard clause (`FailLogic`) va cho log concurrency conflict trong helper |
| 22 | Constructor **khong null-check** tham so nao | `CoreSQL.cs:35-53` | Loi cau hinh DI (thieu pipeline, thieu factory) chi lo ra o lan goi method dau tien duoi dang `NullReferenceException` |
| 23 | Toan bo field la `private` | `CoreSQL.cs:21-33` | Lop con ke thua **khong truy cap duoc** `_logger`, `_dapperDbContext`, `_dbContextRead`, `_dbContextWrite`, `_pipelineRead`, `_pipelineWrite`; muon mo rong phai `override` method `virtual` hoac tu inject lai dependency |
| 24 | `SqlResiliencePolicyFactory` ton tai nhung **khong co code nao trong repo goi `ConfigureReadPolicy`/`ConfigureWritePolicy`** de tao `_pipelineRead`/`_pipelineWrite` | `Data/SQL/Helpers/Policies/SqlResiliencePolicyFactory.cs:75`, `:170`; `CoreSQL.cs:40` | Viec cau hinh pipeline phu thuoc hoan toan vao code dang ky DI **ben ngoai** repo nay. Neu ben ngoai truyen mot `ResiliencePipeline` rong, toan bo retry/circuit breaker cua `CoreSQL` se khong hoat dong — va dieu do khong the phat hien tu source trong repo |
| 25 | Trong repo khong co class nao ke thua `CoreSQL<,,>` va khong co dang ky DI cho no | grep `CoreSQL<` ngoai thu muc `Data/SQL/Core/` = 0 ket qua | Khong the xac minh cach su dung thuc te (gia tri `AuditModel`, cau hinh pipeline, entity nao co `IsDeleted`) **tu source code trong repo nay**; phai tra o cac repo API tieu thu DLL (xem `CopyToOtherLibs` trong `FTELSRCore.Shared.csproj`) |
| 26 | Tham so lambda cua Polly duoc dat ten trung tham so method (`cancellationToken`) trong 3 method raw SQL | `CoreSQL.cs:93`, `:143`, `:193` | De doc sai: token truyen xuong Dapper la token do Polly cap, khong phai truc tiep tham so method. Cac method EF Core dung ten `ct` cho cung vi tri -> style khong dong nhat |
| 27 | **`ChangeTracker.Clear()` duoc goi vo dieu kien sau moi lan luu thanh cong** — ke ca tren `DBContextWrite` do caller cung cap | `WriteDbContext.cs:433` (qua `OnAfterSaveChanges` -> `DispatchDomainEvents`), duoc kich hoat tu `CoreSQLWriteHelper.SaveAsync` (`CoreSQLWriteHelper.cs:96-104`), goi tai `CoreSQL.cs:717-719`, `:752-754`, `:791-793`, `:829-831`, `:867-869`, `:902-904`, `:940-942`, `:977-979` | Voi 4 overload nhan `context` (2.16, 2.18, 2.20, 2.22): **moi entity ma caller dang cho context theo doi deu bi detach** sau loi goi, khong chi entity truyen vao. Nhieu buoc nghiep vu dung chung mot context trong cung transaction se mat tracking giua cac buoc va phai attach/`Update` lai |
| 28 | **Co che audit log khong duoc cai dat**: `DetectChangesAudit` luon `return []`, toan bo than ham nam trong region `NOT SUPPORT` bi comment | `WriteDbContext.cs:356`; he qua tai `WriteDbContext.cs:375-378` (`DispatchAuditLog` thoat ngay) | `AuditModel` truyen vao `CreateAsync`/`UpdateAsync` **chi** dung de gan cac field `Created*`/`Modified*` tren entity `IBaseEntitySQL`; **khong co bang/ban ghi audit log nao duoc ghi**. Moi phat bieu kieu "mat audit khi dung raw SQL" chi dung o phan field audit tren entity, khong phai audit log |
| 29 | `OnBeforeSaveChanges` **chi** set cac field `Modified*` khi `audit is not null`; va **chi** ap dung cho entity implement `IBaseEntitySQL` | `WriteDbContext.cs:131-132`, `:168-180` | `UpdateAsync(entity)` / `UpdateAsync(entities)` goi voi gia tri mac dinh `auditLog = null` -> **khong** cap nhat `ModifiedDate`/`ModifiedUser`; entity khong implement `IBaseEntitySQL` thi khong co field audit nao duoc gan trong moi truong hop. Khong co guard/log nao canh bao |
| 30 | **[GIAI QUYET MOT PHAN]** `IsExecuteNonQueryAsync` truoc day mat ca `CancellationToken` lan Polly. Hien tai da truyen `CancellationToken` qua `CommandDefinition`; van **khong qua Polly** (chu dich). `IDapperSQLDBContext.ExecuteNonQueryAsync` (tu quan connection) va `GetAllExecuteAsync` van **khong duoc `CoreSQL` goi** | `Dapper/IDapperSQLDBContext.cs:18` (`ExecuteNonQueryAsync`), `:82` (`GetAllExecuteAsync`), impl `Dapper/DapperSQLDBContext.cs:28-51`; `CoreSQL` chi dung `GetOne`/`GetAll`/`GetOneExecute` | Capability `GetAllExecuteAsync` van chet; `ExecuteNonQueryAsync` cua Dapper context khong duoc dung tu `CoreSQL` (duong ghi raw SQL cua `CoreSQL` tu goi `SqlMapper.ExecuteAsync` tren connection cua caller) |
| 31 | `_logger.FailLogic` ghi o muc **`LogLevel.Information`**, khong phai Warning/Error | `Extensions/Loggers/LoggerExtensions.cs:179-182` (EventId 107, category `BIZ_LOGIC`) | Guard clause bi kich hoat (script rong, `entity is null`, `entities` rong, `id is null`) **va concurrency conflict** (#33) rat de bi bo lot khi he thong cau hinh minimum level la `Warning`; day la **nguon thong tin duy nhat** ve cac truong hop tra `default`/`null`/`0`/`false` do guard hoac conflict |
| 32 | Nhom `FindOne*`/`FindAll*` EF Core **khong co guard clause va khong ghi log** nao (ngoai `FindByIdAsync` co guard `id == null`), khac nhom raw SQL va nhom ghi | `CoreSQL.cs:300-685` (khong co `_logger` nao duoc goi) | `filters = null` duoc coi la hop le va sinh query khong co `Where` (ngoai `IsDeleted` o nhom `*SortDeleted*`); `sorting` ten sai bi bo qua im lang; khong co dau vet log de phat hien loi goi |
| 33 | **[MOI]** `DbUpdateConcurrencyException` bi **nuot** thanh `0`: `CoreSQLWriteHelper.SaveAsync` bat, log `FailLogic` (Information) va `return 0`. Ap dung cho ca 8 loi goi ghi (Create/Update, 4 overload moi loai) | `CoreSQLWriteHelper.cs:106-111` | Tran ve `0` giong "khong co dong nao duoc ghi"; o overload tuple cac entity tra ve van co `Data != null`. Neu caller bo qua `Result` (dac biet trong transaction nhieu buoc) thi se tiep tuc nhu da thanh cong va co the commit mot phan. Cac exception khac (`DbUpdateException`, `SqlException`...) van noi len, nen hai nhom loi co hanh vi khac nhau |
| 34 | **[MOI]** **Retry luong ghi bi thu hep** thanh `WriteSafeRetrySqlErrors` = {233, 1205, 40613, 49918, 49919, 49920}: **khong retry** `-1`, `64` (mat ket noi giua chung), `-2` (timeout), `SocketException` va exception khong boc duoc `SqlException`. Circuit breaker ghi van dung `ConnectionLevelSqlErrors` (gom `-1`, `64`) | `SqlResiliencePolicyFactory.cs:44-52`, `:58-67`, `:213` (`IsRetryable(ex, false)`), `:241-259` | Mat ket noi giua chung khong con bi retry nen khong the ghi trung do retry, nhung loi tam thoi cua loai nay noi len caller ngay (retry phai do caller quyet dinh). `-1`/`64` van duoc dem vao ti le mo circuit breaker du khong retry. Luong doc van dung `RetryableSqlErrors` rong hon (`:24-36`) |
| 35 | **[MOI]** `sorting` (`SortBuilder`/`SortOption`): ten thuoc tinh khong hop le / khong map trong EF bi **bo qua im lang**, khong log, khong loi; chi sap xep duoc thuoc tinh scalar (`entityType.GetProperties()`); khong co tie-break tu dong theo khoa chinh. `Asc`/`Desc` voi lambda khong dang `x => x.Property` don gian nem `ArgumentException`. `Parse` chi nhan biet token `desc` (khong phan biet hoa thuong) va tien to `-`; token thu hai khac (vi du `asc`) bi bo qua, `-name asc` van la giam dan | `SortOption.cs:16`, `:57-86` (`Parse`), `:98-144` (`ApplySorting`), `:46-48` (`GetPropertyName`), `:156-207` (`SortBuilder`/`Resolve`); ap dung tai `CoreSQL.cs:324`, `:426`, `:464`, `:506`, `:548`, `:595`, `:635`, `:678` | An toan voi du lieu client (khong sinh SQL tu chuoi) nhung de cho ket qua sai thu tu ma khong bao loi khi sai chinh ta. Neu cot sap xep khong duy nhat thi thu tu giua cac dong bang nhau van khong xac dinh. `sorting` **chi** ap dung cho cac `Find*` nhom EF; **khong** ap dung cho `FindOneWithScript*`/`FindAllWithScriptAsync` va `FindByIdAsync` |
| 36 | **[MOI]** Thay doi chu ky cac `Find*`: `selector` (neu co, ban `TDto`) va `sorting` duoc chen **truoc** `cancellationToken`. Thu tu moi: `filters, [isDeleted], [selector], sorting, cancellationToken` | `CoreSQL.cs:300-305`, `:403-407`, `:443-447`, `:486-489`, `:524-529`, `:571-575`, `:614-618`, `:657-660`; `ICoreSQL.cs:106-217` | Code cu goi theo **vi tri** (vi du `FindAllAsync(filters, ct)`, `FindOneSortDeletedAsync<TDto>(filters, false, ct)`) khong con bien dich dung / khong tuong thich nhi phan; can sua sang tham so co ten hoac cap nhat vi tri |
| 37 | **[MOI]** `ApplyUpdate`/`ApplyUpdateRange` **luon bo qua** 7 cot `Created*` (`CreatedUser`, `CreatedDate`, `CreatedUserCode`, `CreatedUserOrganization`, `CreatedUserRegionId`, `CreatedUserLocationId`, `CreatedUserBranchId`) khi entity co cac cot do; ten cot hardcode trong `CreationColumns` | `CoreSQLWriteHelper.cs:21-30`, `:36-47`, `:53-59`; goi tai `CoreSQL.cs:865`, `:900`, `:938`, `:975` | Khong the dung `UpdateAsync` de chu dong sua cac cot nay (vi du migrate du lieu, sua nguoi tao); phai dung cach khac (raw SQL). Cot nao khong nam trong danh sach (vi du `Modified*`) van bi ghi theo `Update` day du. Ten cot khong co trong model EF thi bo qua im lang (`FindProperty` tra `null`) |
| 38 | **[MOI]** `FindOneSortDeletedAsync<TDto>(filters, sorting, isDeleted, selector, ct)` (overload cu) co thu tu tham so khac overload 2.6 (`filters, isDeleted, selector, sorting, ct`); `sorting` kieu `Func<IQueryable,IOrderedQueryable>` bat buoc truyen (khong co default) | `CoreSQL.cs:351-356` vs `:300-305` | De nham khi doi giua hai overload cung ten; goi theo vi tri co the khong bien dich hoac gan sai tham so |
