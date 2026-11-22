using System.Globalization;

namespace EquipmentBorrowing.Api.Common;

public interface ISystemClock
{
    DateTime Today { get; }
    DateTime Now { get; }
}

public sealed class HttpAwareSystemClock : ISystemClock
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IConfiguration _configuration;

    public HttpAwareSystemClock(IHttpContextAccessor httpContextAccessor, IConfiguration configuration)
    {
        _httpContextAccessor = httpContextAccessor;
        _configuration = configuration;
    }

    public DateTime Today => Now.Date;

    public DateTime Now
    {
        get
        {
            var context = _httpContextAccessor.HttpContext;
            if (context != null && context.Request.Headers.TryGetValue("X-Clock-Date", out var headerValue))
            {
                if (DateTime.TryParseExact(headerValue.ToString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedHeaderDate))
                {
                    return DateTime.SpecifyKind(parsedHeaderDate, DateTimeKind.Unspecified);
                }
            }

            var configClock = _configuration["BenchmarkClockDate"];
            if (!string.IsNullOrWhiteSpace(configClock) &&
                DateTime.TryParseExact(configClock, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedConfigDate))
            {
                return DateTime.SpecifyKind(parsedConfigDate, DateTimeKind.Unspecified);
            }

            return DateTime.SpecifyKind(DateTime.Now, DateTimeKind.Unspecified);
        }
    }
}
