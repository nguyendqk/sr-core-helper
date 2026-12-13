using ZiggyCreatures.Caching.Fusion;

namespace FTELSRCore.Caches.Helpers
{
    public static class CoreCacheHelper
    {
        private static readonly FusionCacheEntryOptions FusionCacheEntryOptions =
            new FusionCacheEntryOptions
            {
                // Cache dữ liệu bình thường
                Duration = TimeSpan.FromMinutes(1),

                // Cho phép sử dụng dữ liệu cũ khi backend lỗi
                IsFailSafeEnabled = true,

                // Dữ liệu cũ được phép sử dụng tối đa 30 phút
                FailSafeMaxDuration = TimeSpan.FromMinutes(30),

                // Hạn chế retry Factory liên tục khi đang fail-safe
                FailSafeThrottleDuration = TimeSpan.FromSeconds(60),

                // Factory: thời gian xử lý nghiệp vụ
                FactorySoftTimeout = TimeSpan.FromSeconds(2),
                FactoryHardTimeout = TimeSpan.FromSeconds(5),

                // Redis L2
                DistributedCacheSoftTimeout = TimeSpan.FromSeconds(1),
                DistributedCacheHardTimeout = TimeSpan.FromSeconds(2),

                // Backplane chạy nền
                AllowBackgroundBackplaneOperations = true,

                // Redis operation không chạy nền
                AllowBackgroundDistributedCacheOperations = false
            };

        private static readonly FusionCacheOptions FusionCacheOptions =
            new FusionCacheOptions
            {
                // Circuit breaker cho Redis (L2):
                // Khi Redis lỗi (timeout/OOM/connection), FusionCache sẽ "mở mạch"
                // và tạm không hit Redis trong 2p
                DistributedCacheCircuitBreakerDuration = TimeSpan.FromMinutes(2),

                // Circuit breaker cho backplane (nếu có dùng pub/sub đồng bộ node)
                BackplaneCircuitBreakerDuration = TimeSpan.FromSeconds(20),

                DefaultEntryOptions = FusionCacheEntryOptions
            };

        public static FusionCacheOptions FusionCacheOptionsDefault() => FusionCacheOptions;

        public static FusionCacheEntryOptions FusionCacheEntryOptionsDefault() => FusionCacheEntryOptions;
    }
}