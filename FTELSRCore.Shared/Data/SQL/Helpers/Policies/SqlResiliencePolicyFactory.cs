using Microsoft.Data.SqlClient;
using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;
using System.Data.Common;
using System.Diagnostics;
using System.Net.Sockets;

namespace FTELSRCore.Data.SQL.Helpers.Policies
{
    /// <summary>
    /// Factory xây dựng các Polly resilience pipeline (circuit breaker + retry) áp dụng cho kết nối SQL Server,
    /// với hai cấu hình riêng cho luồng đọc (<see cref="ConfigureReadPolicy"/>) và luồng ghi
    /// (<see cref="ConfigureWritePolicy"/>).
    /// </summary>
    public class SqlResiliencePolicyFactory
    {
        private static readonly ActivitySource ActivitySource = new(OpenTelemetryConstant.SqlResilienceActivitySource);

        /// <summary>
        /// SQL errors cần retry (connection + transient app-level)
        /// </summary>
        ///
        private static readonly HashSet<int> RetryableSqlErrors =
        [
            -2,     // Command timeout
            -1,     // Connection broken
            64,     // Communication link failure
            233,    // Connection initialization error
            1205,   // Deadlock
            20000,  // Instance not found
            40613,  // Azure SQL database unavailable
            49918,  // Cannot process request, not enough resources
            49919,  // Cannot process create/update request
            49920   // Cannot process request, too many operations
        ];

        /// <summary>
        /// SQL errors an toàn để retry khi GHI: chắc chắn lệnh chưa được thực thi hoặc đã bị server rollback hoàn toàn.
        /// Cố ý KHÔNG gồm -2 (timeout), -1 và 64 (mất kết nối giữa chừng): lúc đó không biết dữ liệu đã commit hay chưa,
        /// retry có thể ghi trùng bản ghi.
        /// </summary>
        ///
        private static readonly HashSet<int> WriteSafeRetrySqlErrors =
        [
            233,    // Connection initialization error (chưa gửi lệnh)
            1205,   // Deadlock victim (đã rollback)
            40613,  // Azure SQL database unavailable
            49918,  // Not enough resources (bị từ chối trước khi chạy)
            49919,  // Cannot process create/update request
            49920   // Too many operations
        ];

        /// <summary>
        /// SQL errors chỉ ra server/connection thực sự gặp sự cố (trigger CB)
        /// </summary>
        ///
        private static readonly HashSet<int> ConnectionLevelSqlErrors =
        [
            -1,     // Connection broken
            64,     // Communication link failure
            233,    // Connection initialization error
            40613,  // Azure SQL database unavailable
            49918,  // Not enough resources
            49919,  // Cannot process create/update request
            49920   // Too many operations
        ];

        /// <summary>
        /// Pipeline cho SQL Read: retry 3 lần exponential+jitter, CB 60%/5req/10s → break 20s.
        /// </summary>
        /// <param name="logger"></param>
        /// <param name="builder"></param>
        ///
        public static void ConfigureReadPolicy(ResiliencePipelineBuilder builder, ILogger logger)
        {
            builder
                 .AddCircuitBreaker(
                    new CircuitBreakerStrategyOptions
                    {
                        ShouldHandle = args => new ValueTask<bool>(
                            args.Outcome.Exception is { } ex && IsConnectionLevel(ex)),
                        FailureRatio = 0.6,
                        MinimumThroughput = 5,
                        SamplingDuration = TimeSpan.FromSeconds(10),
                        BreakDuration = TimeSpan.FromSeconds(20),
                        OnOpened = args =>
                        {
                            using Activity activity = ActivitySource.StartActivity("sql.circuit_breaker.open", ActivityKind.Internal);

                            activity?.SetTag("db.system", "mssql");
                            activity?.SetTag("resilience.state", "open");
                            activity?.SetTag("resilience.type", "circuit_breaker");
                            activity?.SetTag("resilience.break_duration_ms", args.BreakDuration.TotalMilliseconds);

                            logger.Warning(
                                className: nameof(SqlResiliencePolicyFactory),
                                methodName: nameof(ConfigureReadPolicy),
                                e: args.Outcome.Exception,
                                message: $"[CB OPEN] blocking DB for {args.BreakDuration.TotalSeconds:F0}s");

                            return default;
                        },
                        OnClosed = args =>
                        {
                            using Activity activity = ActivitySource.StartActivity("sql.circuit_breaker.closed", ActivityKind.Internal);

                            activity?.SetTag("db.system", "mssql");
                            activity?.SetTag("resilience.state", "closed");
                            activity?.SetTag("resilience.type", "circuit_breaker");

                            logger.Warning(
                                className: nameof(SqlResiliencePolicyFactory),
                                methodName: nameof(ConfigureReadPolicy),
                                message: "[CB CLOSED] DB restored");

                            return default;
                        },
                        OnHalfOpened = args =>
                        {
                            using Activity activity = ActivitySource.StartActivity("sql.circuit_breaker.half_open", ActivityKind.Internal);

                            activity?.SetTag("db.system", "mssql");
                            activity?.SetTag("resilience.state", "half_open");
                            activity?.SetTag("resilience.type", "circuit_breaker");

                            logger.Warning(
                                className: nameof(SqlResiliencePolicyFactory),
                                methodName: nameof(ConfigureReadPolicy),
                                message: "[CB HALF-OPEN] probing DB");

                            return default;
                        }
                    })
                .AddRetry(
                    new RetryStrategyOptions
                    {
                        ShouldHandle = args => new ValueTask<bool>(args.Outcome.Exception is { } ex && IsRetryable(ex, true)),
                        MaxRetryAttempts = 3,
                        Delay = TimeSpan.FromMilliseconds(200),
                        BackoffType = DelayBackoffType.Exponential,
                        UseJitter = true,
                        OnRetry = args =>
                        {
                            using Activity activity = ActivitySource.StartActivity("sql.retry", ActivityKind.Internal);

                            activity?.SetTag("db.system", "mssql");
                            activity?.SetTag("retry.max_attempts", 3);
                            activity?.SetTag("resilience.type", "retry");
                            activity?.SetTag("retry.attempt", args.AttemptNumber + 1);
                            activity?.SetTag("retry.delay_ms", args.RetryDelay.TotalMilliseconds);

                            logger.Warning(
                                className: nameof(SqlResiliencePolicyFactory),
                                methodName: nameof(ConfigureReadPolicy),
                                e: args.Outcome.Exception,
                                message: $"[RETRY {args.AttemptNumber + 1}/{3}] wait {args.RetryDelay.TotalMilliseconds:F0}ms");

                            return default;
                        }
                    });
        }

        /// <summary>
        /// Pipeline cho SQL Write: retry 1 lần CHỈ lỗi chắc chắn chưa ghi / đã rollback (xem WriteSafeRetrySqlErrors), CB 50%/10req/15s → break 60s.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="logger"></param>
        ///
        public static void ConfigureWritePolicy(ResiliencePipelineBuilder builder, ILogger logger)
        {
            builder
                .AddCircuitBreaker(
                    new CircuitBreakerStrategyOptions
                    {
                        ShouldHandle = args => new ValueTask<bool>(args.Outcome.Exception is { } ex && IsConnectionLevel(ex)),
                        FailureRatio = 0.5,
                        MinimumThroughput = 10,
                        BreakDuration = TimeSpan.FromSeconds(60),
                        SamplingDuration = TimeSpan.FromSeconds(15),
                        OnOpened = args =>
                        {
                            logger.Warning(
                                className: nameof(SqlResiliencePolicyFactory),
                                methodName: nameof(ConfigureWritePolicy),
                                e: args.Outcome.Exception,
                                message: $"[CB OPEN] blocking DB for {args.BreakDuration.TotalSeconds:F0}s");

                            return default;
                        },
                        OnClosed = args =>
                        {
                            logger.Warning(
                                className: nameof(SqlResiliencePolicyFactory),
                                methodName: nameof(ConfigureWritePolicy),
                                message: "[CB CLOSED] DB restored");

                            return default;
                        },
                        OnHalfOpened = args =>
                        {
                            logger.Info(
                                className: nameof(SqlResiliencePolicyFactory),
                                methodName: nameof(ConfigureWritePolicy),
                                message: "[CB HALF-OPEN] probing DB");

                            return default;
                        }
                    })
                .AddRetry(
                    new RetryStrategyOptions
                    {
                        ShouldHandle = args => new ValueTask<bool>(args.Outcome.Exception is { } ex && IsRetryable(ex, false)),
                        MaxRetryAttempts = 1,
                        Delay = TimeSpan.FromMilliseconds(300),
                        BackoffType = DelayBackoffType.Exponential,
                        UseJitter = true,
                        OnRetry = args =>
                        {
                            logger.Warning(
                                className: nameof(SqlResiliencePolicyFactory),
                                methodName: nameof(ConfigureWritePolicy),
                                e: args.Outcome.Exception,
                                message: $"[RETRY {args.AttemptNumber + 1}/{1}] wait {args.RetryDelay.TotalMilliseconds:F0}ms");

                            return default;
                        }
                    });
        }

        /// <summary>
        /// Xác định một ngoại lệ có nên được retry hay không. Nếu bóc tách được <see cref="SqlException"/>,
        /// kiểm tra mã lỗi thuộc <c>RetryableSqlErrors</c> (khi <paramref name="handleAllTransient"/> là true,
        /// dùng cho read) hoặc chỉ <c>ConnectionLevelSqlErrors</c> (khi false, dùng cho write). Ngoài SqlException,
        /// <see cref="SocketException"/> luôn được coi là retryable; khi <paramref name="handleAllTransient"/> là
        /// true còn chấp nhận thêm <see cref="TimeoutException"/> và các <see cref="DbException"/> khác.
        /// </summary>
        /// <param name="ex">Ngoại lệ cần kiểm tra.</param>
        /// <param name="handleAllTransient">true để xử lý rộng các lỗi transient (dùng cho read); false để chỉ xử lý lỗi connection-level (dùng cho write).</param>
        /// <returns>true nếu ngoại lệ được coi là có thể retry.</returns>
        private static bool IsRetryable(Exception ex, bool handleAllTransient)
        {
            if (UnwrapSqlException(ex) is { } sqlEx)
            {
                return handleAllTransient
                    ? RetryableSqlErrors.Contains(sqlEx.Number)
                    : WriteSafeRetrySqlErrors.Contains(sqlEx.Number);
            }

            if (!handleAllTransient)
            {
                // Ghi: không xác định được SqlException thì không biết lệnh đã chạy chưa, không retry.
                return false;
            }

            return ex is SocketException
                || ex is TimeoutException
                || (ex is DbException && ex is not SqlException);
        }

        /// <summary>
        /// Xác định một ngoại lệ có phải là sự cố ở mức connection/server hay không (dùng để kích hoạt circuit
        /// breaker). Nếu bóc tách được <see cref="SqlException"/>, kiểm tra mã lỗi thuộc <c>ConnectionLevelSqlErrors</c>;
        /// ngược lại coi <see cref="SocketException"/> cũng là lỗi connection-level.
        /// </summary>
        /// <param name="ex">Ngoại lệ cần kiểm tra.</param>
        /// <returns>true nếu ngoại lệ là sự cố connection/server.</returns>
        private static bool IsConnectionLevel(Exception ex)
        {
            if (UnwrapSqlException(ex) is { } sqlEx)
            {
                return ConnectionLevelSqlErrors.Contains(sqlEx.Number);
            }

            return ex is SocketException;
        }

        /// <summary>
        /// EF Core bọc lỗi ghi (SaveChangesAsync) trong DbUpdateException, SqlException thật
        /// nằm ở InnerException — cần bóc tách để policy nhận diện đúng lỗi connection-level.
        /// </summary>
        /// <param name="ex"></param>
        /// <returns></returns>
        private static SqlException UnwrapSqlException(Exception ex)
        {
            Exception current = ex;

            while (current is not null)
            {
                if (current is SqlException sqlException)
                {
                    return sqlException;
                }

                current = current.InnerException;
            }

            return null;
        }
    }
}