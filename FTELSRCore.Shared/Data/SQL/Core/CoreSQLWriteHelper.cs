using FTELSRCore.Data.SQL.DbContexts.Write;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Polly;
using System.Runtime.CompilerServices;

namespace FTELSRCore.Data.SQL.Core
{
    /// <summary>
    /// Các hàm dùng chung cho thao tác ghi của <see cref="CoreSQL{TEntity, DBContextRead, DBContextWrite}"/>
    /// và <see cref="CoreSQL{TEntityFrom, TEntityTo, DBContextRead, DBContextWrite}"/>.
    /// </summary>
    internal static class CoreSQLWriteHelper
    {
        private const string IsDeleted = "IsDeleted";

        /// <summary>
        /// Các cột chỉ được gán lúc tạo mới. Khi Update không được ghi đè (tránh DTO/entity map thiếu làm mất giá trị gốc).
        /// </summary>
        ///
        private static readonly string[] CreationColumns =
        [
            "CreatedUser",
            "CreatedDate",
            "CreatedUserCode",
            "CreatedUserOrganization",
            "CreatedUserRegionId",
            "CreatedUserLocationId",
            "CreatedUserBranchId"
        ];

        /// <summary>
        /// Đánh dấu entity là Modified nhưng giữ nguyên các cột "Created*" đang có trong DB.
        /// </summary>
        ///
        internal static void ApplyUpdate<TEntity>(DbContext context, TEntity entity) where TEntity : class
        {
            EntityEntry<TEntity> entry = context.Set<TEntity>().Update(entity);

            foreach (string column in CreationColumns)
            {
                if (entry.Metadata.FindProperty(column) is not null)
                {
                    entry.Property(column).IsModified = false;
                }
            }
        }

        /// <summary>
        /// Phiên bản danh sách của <see cref="ApplyUpdate{TEntity}"/>.
        /// </summary>
        ///
        internal static void ApplyUpdateRange<TEntity>(DbContext context, IEnumerable<TEntity> entities) where TEntity : class
        {
            foreach (TEntity entity in entities)
            {
                ApplyUpdate(context, entity);
            }
        }

        /// <summary>
        /// Trả về true nếu entity đã bị xoá mềm. Entity không có cột IsDeleted thì luôn là false.
        /// </summary>
        ///
        internal static bool IsSoftDeleted<TEntity>(DbContext context, TEntity entity) where TEntity : class
        {
            EntityEntry<TEntity> entry = context.Entry(entity);

            return entry.Metadata.FindProperty(IsDeleted) is not null
                && entry.Property(IsDeleted).CurrentValue is true;
        }

        /// <summary>
        /// Lưu thay đổi qua pipeline ghi và xử lý xung đột concurrency.
        /// <list type="bullet">
        /// <item>Khi <paramref name="context"/> đang nằm trong transaction do caller quản lý thì KHÔNG retry:
        /// lỗi (vd. deadlock) đã rollback cả transaction, chạy lại riêng câu lệnh này sẽ sai ngữ cảnh.</item>
        /// <item><see cref="DbUpdateConcurrencyException"/> (bản ghi bị sửa/xoá bởi phiên khác, hoặc RowVersion lệch)
        /// được ghi log và trả về 0 thay vì ném lỗi, đúng với quy ước "0 = không ghi được".</item>
        /// </list>
        /// </summary>
        ///
        internal static async Task<int> SaveAsync<TContext>(
            TContext context,
            ResiliencePipeline pipeline,
            ILogger logger,
            AuditModel auditLog,
            CancellationToken cancellationToken,
            [CallerMemberName] string caller = "")
            where TContext : WriteDbContext<TContext>
        {
            try
            {
                if (context.Database.CurrentTransaction is not null)
                {
                    return await context.SaveChangesAsync(
                        audit: auditLog, cancellationToken: cancellationToken).ConfigureAwait(false);
                }

                return await pipeline.ExecuteAsync(
                    async ct =>
                        await context.SaveChangesAsync(
                            audit: auditLog, cancellationToken: ct).ConfigureAwait(false),
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                logger.FailLogic(nameof(CoreSQLWriteHelper), caller, "concurrency conflict: bản ghi đã bị thay đổi hoặc không còn tồn tại", ex);

                return 0;
            }
        }
    }
}
