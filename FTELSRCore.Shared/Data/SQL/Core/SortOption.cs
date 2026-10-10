using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using System.Linq.Expressions;

namespace FTELSRCore.Data.SQL.Core
{
    /// <summary>
    /// Một tiêu chí sắp xếp do người dùng truyền vào lúc chạy (không cần viết cứng lambda trong code).
    /// Truyền nhiều <see cref="SortOption"/> theo thứ tự ưu tiên: phần tử đầu là OrderBy, các phần tử sau là ThenBy.
    /// Tên thuộc tính không phân biệt hoa thường và phải là thuộc tính được map trong model EF; tên không hợp lệ sẽ bị bỏ qua
    /// (an toàn với dữ liệu đến từ client).
    /// </summary>
    /// <param name="Property">Tên thuộc tính cần sắp xếp, ví dụ: "CreatedDate".</param>
    /// <param name="Descending">true để sắp xếp giảm dần (mặc định tăng dần).</param>
    ///
    public sealed record SortOption(string Property, bool Descending = false)
    {
        /// <summary>
        /// Tạo tiêu chí sắp xếp tăng dần từ lambda, ví dụ: <c>SortOption.Asc&lt;MyEntity&gt;(x =&gt; x.CreatedDate)</c>.
        /// Tên thuộc tính được lấy từ lambda nên đổi tên property sẽ báo lỗi biên dịch, và dùng được cho cả
        /// <c>TEntityFrom</c> (map theo tên sang <c>TEntityTo</c>).
        /// </summary>
        /// <param name="keySelector">Lambda chọn thuộc tính, chỉ nhận dạng <c>x =&gt; x.Property</c>.</param>
        ///
        public static SortOption Asc<T>(Expression<Func<T, object>> keySelector) =>
            new(GetPropertyName(keySelector), false);

        /// <summary>
        /// Tạo tiêu chí sắp xếp giảm dần từ lambda, ví dụ: <c>SortOption.Desc&lt;MyEntity&gt;(x =&gt; x.CreatedDate)</c>.
        /// </summary>
        /// <param name="keySelector">Lambda chọn thuộc tính, chỉ nhận dạng <c>x =&gt; x.Property</c>.</param>
        ///
        public static SortOption Desc<T>(Expression<Func<T, object>> keySelector) =>
            new(GetPropertyName(keySelector), true);

        private static string GetPropertyName<T>(Expression<Func<T, object>> keySelector)
        {
            Expression body = keySelector?.Body;

            // Giá trị kiểu value type (int, DateTime...) được bọc Convert(object) trong Func<T, object>.
            if (body is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } unary)
            {
                body = unary.Operand;
            }

            return body is MemberExpression { Expression: ParameterExpression } member
                ? member.Member.Name
                : throw new ArgumentException("Chỉ hỗ trợ lambda dạng x => x.Property.", nameof(keySelector));
        }

        /// <summary>
        /// Phân tích chuỗi sắp xếp dạng "CreatedDate desc, Id asc, Name" (hoặc dấu "-" cho giảm dần: "-CreatedDate,Id")
        /// thành danh sách <see cref="SortOption"/>. Chuỗi rỗng trả về null.
        /// </summary>
        /// <param name="sort">Chuỗi sắp xếp, các tiêu chí cách nhau bởi dấu phẩy.</param>
        ///
        public static SortOption[] Parse(string sort)
        {
            if (string.IsNullOrWhiteSpace(sort))
            {
                return null;
            }

            List<SortOption> result = [];

            foreach (string part in sort.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                bool descending = part.StartsWith('-');

                string[] tokens = part.TrimStart('-', '+').Split(' ', StringSplitOptions.RemoveEmptyEntries);

                if (tokens.Length <= 0)
                {
                    continue;
                }

                if (tokens.Length > 1 && tokens[1].Equals("desc", StringComparison.OrdinalIgnoreCase))
                {
                    descending = true;
                }

                result.Add(new SortOption(tokens[0], descending));
            }

            return result.Count > 0 ? [.. result] : null;
        }
    }

    internal static class SortOptionExtensions
    {
        /// <summary>
        /// Áp dụng danh sách tiêu chí sắp xếp lên query. Danh sách null/rỗng hoặc không có tên hợp lệ thì giữ nguyên query.
        /// </summary>
        /// <param name="query">Query cần sắp xếp.</param>
        /// <param name="sorting">Danh sách tiêu chí sắp xếp.</param>
        /// <param name="entityType">Metadata của entity trong model EF, dùng để kiểm tra và chuẩn hoá tên thuộc tính.</param>
        ///
        internal static IQueryable<T> ApplySorting<T>(this IQueryable<T> query, SortOption[] sorting, IEntityType entityType)
        {
            if (sorting is null || sorting.Length <= 0 || entityType is null)
            {
                return query;
            }

            IOrderedQueryable<T> ordered = null;

            foreach (SortOption option in sorting)
            {
                if (string.IsNullOrWhiteSpace(option?.Property))
                {
                    continue;
                }

                IProperty property =
                    entityType.GetProperties().FirstOrDefault(
                        p => p.Name.Equals(option.Property.Trim(), StringComparison.OrdinalIgnoreCase));

                if (property is null)
                {
                    continue;
                }

                ParameterExpression parameter = Expression.Parameter(typeof(T), "x");

                Expression<Func<T, object>> keySelector =
                    Expression.Lambda<Func<T, object>>(
                        Expression.Convert(
                            Expression.Call(
                                typeof(EF), nameof(EF.Property), [property.ClrType],
                                parameter, Expression.Constant(property.Name)),
                            typeof(object)),
                        parameter);

                ordered = (ordered, option.Descending) switch
                {
                    (null, false) => query.OrderBy(keySelector),
                    (null, true) => query.OrderByDescending(keySelector),
                    (_, false) => ordered.ThenBy(keySelector),
                    (_, true) => ordered.ThenByDescending(keySelector)
                };
            }

            return ordered ?? query;
        }
    }
}

namespace FTELSRCore.Data.SQL.Core
{
    /// <summary>
    /// Builder tạo danh sách <see cref="SortOption"/>. Kiểu entity được repo cấp sẵn nên người dùng không cần ghi
    /// <c>&lt;MyEntity&gt;</c>: <c>sorting: s =&gt; s.Desc(x =&gt; x.CreatedDate).Asc(x =&gt; x.Id)</c>.
    /// </summary>
    /// <typeparam name="T">Kiểu entity mà repo nhận filter (<c>TEntity</c> hoặc <c>TEntityFrom</c>).</typeparam>
    ///
    public sealed class SortBuilder<T>
    {
        private readonly List<SortOption> _options = [];

        /// <summary>Thêm tiêu chí sắp xếp tăng dần, ví dụ: <c>s.Asc(x =&gt; x.Id)</c>.</summary>
        public SortBuilder<T> Asc(Expression<Func<T, object>> keySelector)
        {
            _options.Add(SortOption.Asc(keySelector));

            return this;
        }

        /// <summary>Thêm tiêu chí sắp xếp giảm dần, ví dụ: <c>s.Desc(x =&gt; x.CreatedDate)</c>.</summary>
        public SortBuilder<T> Desc(Expression<Func<T, object>> keySelector)
        {
            _options.Add(SortOption.Desc(keySelector));

            return this;
        }

        /// <summary>Thêm tiêu chí sắp xếp theo tên thuộc tính (dùng cho dữ liệu client gửi lên).</summary>
        /// <param name="property">Tên thuộc tính, không phân biệt hoa thường.</param>
        /// <param name="descending">true để giảm dần.</param>
        public SortBuilder<T> By(string property, bool descending = false)
        {
            _options.Add(new SortOption(property, descending));

            return this;
        }

        /// <summary>Thêm các tiêu chí từ chuỗi, xem <see cref="SortOption.Parse(string)"/>.</summary>
        /// <param name="sort">Ví dụ: "createdDate desc, id" hoặc "-createdDate,id".</param>
        public SortBuilder<T> Parse(string sort)
        {
            if (SortOption.Parse(sort) is { } parsed)
            {
                _options.AddRange(parsed);
            }

            return this;
        }

        /// <summary>
        /// Chạy delegate người dùng truyền vào và trả về danh sách tiêu chí; delegate null thì trả về null.
        /// </summary>
        internal static SortOption[] Resolve(Func<SortBuilder<T>, SortBuilder<T>> sorting)
        {
            SortBuilder<T> builder = sorting?.Invoke(new SortBuilder<T>());

            return builder is null || builder._options.Count <= 0 ? null : [.. builder._options];
        }
    }
}
