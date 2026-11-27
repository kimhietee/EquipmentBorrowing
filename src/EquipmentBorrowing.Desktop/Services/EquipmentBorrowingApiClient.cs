using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EquipmentBorrowing.Application.Models;
using EquipmentBorrowing.Domain;

namespace EquipmentBorrowing.Desktop.Services;

public record ClientResult<T>(
    bool Success,
    T? Data,
    string Message,
    HttpStatusCode? StatusCode = null,
    bool IsUnreachable = false,
    bool IsUnknownOutcome = false)
{
    public bool IsServerError => StatusCode == HttpStatusCode.InternalServerError;
    public bool IsConflict => StatusCode == HttpStatusCode.Conflict;
    public bool IsValidation => StatusCode == HttpStatusCode.BadRequest;
    public bool IsNotFound => StatusCode == HttpStatusCode.NotFound;

    public static ClientResult<T> Ok(T data, string message = "Success.")
        => new(true, data, message, HttpStatusCode.OK);

    public static ClientResult<T> HttpError(HttpStatusCode statusCode, string message)
        => new(false, default, message, statusCode, false, false);

    public static ClientResult<T> Unreachable(string message = "API server is unreachable. Please verify the API is running and try again.")
        => new(false, default, message, null, true, false);

    public static ClientResult<T> UnknownOutcome(string message = "Connection was lost while awaiting confirmation. The commit outcome is unknown — do not automatically retry; refresh and verify current state before retrying.")
        => new(false, default, message, null, false, true);
}

public interface IEquipmentBorrowingApiClient
{
    Task<ClientResult<bool>> CheckHealthAsync(CancellationToken cancellationToken = default);

    Task<ClientResult<List<Equipment>>> GetEquipmentAsync(bool? availableOnly = null, CancellationToken cancellationToken = default);
    Task<ClientResult<Equipment>> GetEquipmentByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<ClientResult<Equipment>> RegisterEquipmentAsync(string? code, string? name, string? description, CancellationToken cancellationToken = default);
    Task<ClientResult<Equipment>> UpdateEquipmentAsync(int id, string? code, string? name, string? description, CancellationToken cancellationToken = default);

    Task<ClientResult<List<Student>>> GetStudentsAsync(string? search = null, CancellationToken cancellationToken = default);
    Task<ClientResult<Student>> GetStudentByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<ClientResult<Student>> RegisterStudentAsync(string? studentNumber, string? fullName, string? contact, CancellationToken cancellationToken = default);
    Task<ClientResult<Student>> UpdateStudentAsync(int id, string? studentNumber, string? fullName, string? contact, CancellationToken cancellationToken = default);
    Task<ClientResult<Student>> SetStudentEligibilityAsync(int id, bool isEligible, CancellationToken cancellationToken = default);

    Task<ClientResult<Borrowing>> CreateBorrowingAsync(int studentId, int equipmentId, DateTime expectedReturnDate, CancellationToken cancellationToken = default);
    Task<ClientResult<IReadOnlyList<Borrowing>>> CheckoutMultipleAsync(int studentId, IReadOnlyList<int> equipmentIds, DateTime expectedReturnDate, CancellationToken cancellationToken = default);
    Task<ClientResult<Borrowing>> ReturnBorrowingAsync(int id, CancellationToken cancellationToken = default);
    Task<ClientResult<List<ActiveBorrowingDetails>>> GetActiveBorrowingsAsync(CancellationToken cancellationToken = default);
    Task<ClientResult<List<BorrowingRecordDetails>>> SearchBorrowingsAsync(BorrowingSearchQuery query, CancellationToken cancellationToken = default);
    Task<ClientResult<List<BorrowingRecordDetails>>> GetStudentBorrowingHistoryAsync(int studentId, CancellationToken cancellationToken = default);
    Task<ClientResult<List<BorrowingRecordDetails>>> GetEquipmentBorrowingHistoryAsync(int equipmentId, CancellationToken cancellationToken = default);
}

public class EquipmentBorrowingApiClient : IEquipmentBorrowingApiClient
{
    private readonly HttpClient _http;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public EquipmentBorrowingApiClient(HttpClient http)
    {
        _http = http;
    }

    public async Task<ClientResult<bool>> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _http.GetAsync("/api/v1/equipment", cancellationToken);
            if (response.IsSuccessStatusCode)
                return ClientResult<bool>.Ok(true);

            var err = await ReadErrorAsync(response);
            return ClientResult<bool>.HttpError(response.StatusCode, err);
        }
        catch (HttpRequestException)
        {
            return ClientResult<bool>.Unreachable();
        }
        catch (Exception ex)
        {
            return ClientResult<bool>.Unreachable($"Unable to connect to API: {ex.Message}");
        }
    }

    public async Task<ClientResult<List<Equipment>>> GetEquipmentAsync(bool? availableOnly = null, CancellationToken cancellationToken = default)
    {
        var url = "/api/v1/equipment";
        if (availableOnly.HasValue)
            url += $"?available={availableOnly.Value.ToString().ToLowerInvariant()}";

        return await SendAsync(
            () => _http.GetAsync(url, cancellationToken),
            async response =>
            {
                var dtos = await response.Content.ReadFromJsonAsync<List<ApiEquipmentDto>>(JsonOptions, cancellationToken);
                var list = (dtos ?? new()).Select(d => new Equipment(d.Id, d.EquipmentCode, d.Name, d.Description, d.IsAvailable)).ToList();
                return list;
            });
    }

    public async Task<ClientResult<Equipment>> GetEquipmentByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        return await SendAsync(
            () => _http.GetAsync($"/api/v1/equipment/{id}", cancellationToken),
            async response =>
            {
                var d = await response.Content.ReadFromJsonAsync<ApiEquipmentDto>(JsonOptions, cancellationToken);
                return new Equipment(d!.Id, d.EquipmentCode, d.Name, d.Description, d.IsAvailable);
            });
    }

    public async Task<ClientResult<Equipment>> RegisterEquipmentAsync(string? code, string? name, string? description, CancellationToken cancellationToken = default)
    {
        var payload = new { equipmentCode = code, name = name, description = description };
        return await SendAsync(
            () => _http.PostAsJsonAsync("/api/v1/equipment", payload, JsonOptions, cancellationToken),
            async response =>
            {
                var d = await response.Content.ReadFromJsonAsync<ApiEquipmentDto>(JsonOptions, cancellationToken);
                return new Equipment(d!.Id, d.EquipmentCode, d.Name, d.Description, d.IsAvailable);
            },
            isMutating: true);
    }

    public async Task<ClientResult<Equipment>> UpdateEquipmentAsync(int id, string? code, string? name, string? description, CancellationToken cancellationToken = default)
    {
        var payload = new { equipmentCode = code, name = name, description = description };
        return await SendAsync(
            () => _http.PutAsJsonAsync($"/api/v1/equipment/{id}", payload, JsonOptions, cancellationToken),
            async response =>
            {
                var d = await response.Content.ReadFromJsonAsync<ApiEquipmentDto>(JsonOptions, cancellationToken);
                return new Equipment(d!.Id, d.EquipmentCode, d.Name, d.Description, d.IsAvailable);
            },
            isMutating: true);
    }

    public async Task<ClientResult<List<Student>>> GetStudentsAsync(string? search = null, CancellationToken cancellationToken = default)
    {
        var url = "/api/v1/students";
        if (!string.IsNullOrWhiteSpace(search))
            url += $"?search={Uri.EscapeDataString(search.Trim())}";

        return await SendAsync(
            () => _http.GetAsync(url, cancellationToken),
            async response =>
            {
                var dtos = await response.Content.ReadFromJsonAsync<List<ApiStudentDto>>(JsonOptions, cancellationToken);
                var list = (dtos ?? new()).Select(d => new Student(d.Id, d.StudentNumber, d.FullName, d.IsEligible, d.Contact)).ToList();
                return list;
            });
    }

    public async Task<ClientResult<Student>> GetStudentByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        return await SendAsync(
            () => _http.GetAsync($"/api/v1/students/{id}", cancellationToken),
            async response =>
            {
                var d = await response.Content.ReadFromJsonAsync<ApiStudentDto>(JsonOptions, cancellationToken);
                return new Student(d!.Id, d.StudentNumber, d.FullName, d.IsEligible, d.Contact);
            });
    }

    public async Task<ClientResult<Student>> RegisterStudentAsync(string? studentNumber, string? fullName, string? contact, CancellationToken cancellationToken = default)
    {
        var payload = new { studentNumber = studentNumber, fullName = fullName, contact = contact };
        return await SendAsync(
            () => _http.PostAsJsonAsync("/api/v1/students", payload, JsonOptions, cancellationToken),
            async response =>
            {
                var d = await response.Content.ReadFromJsonAsync<ApiStudentDto>(JsonOptions, cancellationToken);
                return new Student(d!.Id, d.StudentNumber, d.FullName, d.IsEligible, d.Contact);
            },
            isMutating: true);
    }

    public async Task<ClientResult<Student>> UpdateStudentAsync(int id, string? studentNumber, string? fullName, string? contact, CancellationToken cancellationToken = default)
    {
        var payload = new { studentNumber = studentNumber, fullName = fullName, contact = contact };
        return await SendAsync(
            () => _http.PutAsJsonAsync($"/api/v1/students/{id}", payload, JsonOptions, cancellationToken),
            async response =>
            {
                var d = await response.Content.ReadFromJsonAsync<ApiStudentDto>(JsonOptions, cancellationToken);
                return new Student(d!.Id, d.StudentNumber, d.FullName, d.IsEligible, d.Contact);
            },
            isMutating: true);
    }

    public async Task<ClientResult<Student>> SetStudentEligibilityAsync(int id, bool isEligible, CancellationToken cancellationToken = default)
    {
        var payload = new { isEligible = isEligible };
        return await SendAsync(
            () => _http.PatchAsJsonAsync($"/api/v1/students/{id}/eligibility", payload, JsonOptions, cancellationToken),
            async response =>
            {
                var d = await response.Content.ReadFromJsonAsync<ApiStudentDto>(JsonOptions, cancellationToken);
                return new Student(d!.Id, d.StudentNumber, d.FullName, d.IsEligible, d.Contact);
            },
            isMutating: true);
    }

    public async Task<ClientResult<Borrowing>> CreateBorrowingAsync(int studentId, int equipmentId, DateTime expectedReturnDate, CancellationToken cancellationToken = default)
    {
        var payload = new
        {
            studentId = studentId,
            equipmentId = equipmentId,
            expectedReturnDate = expectedReturnDate.ToString("yyyy-MM-dd")
        };

        return await SendAsync(
            () => _http.PostAsJsonAsync("/api/v1/borrowings", payload, JsonOptions, cancellationToken),
            async response =>
            {
                var d = await response.Content.ReadFromJsonAsync<ApiBorrowingDto>(JsonOptions, cancellationToken);
                return MapBorrowing(d!);
            },
            isMutating: true);
    }

    public async Task<ClientResult<IReadOnlyList<Borrowing>>> CheckoutMultipleAsync(int studentId, IReadOnlyList<int> equipmentIds, DateTime expectedReturnDate, CancellationToken cancellationToken = default)
    {
        var payload = new
        {
            studentId = studentId,
            equipmentIds = equipmentIds,
            expectedReturnDate = expectedReturnDate.ToString("yyyy-MM-dd")
        };

        return await SendAsync(
            () => _http.PostAsJsonAsync("/api/v1/checkout-requests", payload, JsonOptions, cancellationToken),
            async response =>
            {
                var doc = await response.Content.ReadFromJsonAsync<ApiCheckoutResponse>(JsonOptions, cancellationToken);
                var list = (doc?.Borrowings ?? new List<ApiBorrowingDto>()).Select(MapBorrowing).ToList();
                return (IReadOnlyList<Borrowing>)list;
            },
            isMutating: true);
    }

    public async Task<ClientResult<Borrowing>> ReturnBorrowingAsync(int id, CancellationToken cancellationToken = default)
    {
        return await SendAsync(
            () => _http.PostAsJsonAsync($"/api/v1/borrowings/{id}/return", new { }, JsonOptions, cancellationToken),
            async response =>
            {
                var d = await response.Content.ReadFromJsonAsync<ApiBorrowingDto>(JsonOptions, cancellationToken);
                return MapBorrowing(d!);
            },
            isMutating: true);
    }

    public async Task<ClientResult<List<ActiveBorrowingDetails>>> GetActiveBorrowingsAsync(CancellationToken cancellationToken = default)
    {
        return await SendAsync(
            () => _http.GetAsync("/api/v1/borrowings?status=Active", cancellationToken),
            async response =>
            {
                var dtos = await response.Content.ReadFromJsonAsync<List<ApiBorrowingDto>>(JsonOptions, cancellationToken);
                var list = (dtos ?? new()).Select(d => new ActiveBorrowingDetails(
                    d.Id,
                    d.StudentNumber ?? string.Empty,
                    d.StudentName ?? string.Empty,
                    d.EquipmentCode ?? string.Empty,
                    d.EquipmentName ?? string.Empty,
                    DateTime.Parse(d.BorrowedDate),
                    DateTime.Parse(d.ExpectedReturnDate)
                )).ToList();
                return list;
            });
    }

    public async Task<ClientResult<List<BorrowingRecordDetails>>> SearchBorrowingsAsync(BorrowingSearchQuery query, CancellationToken cancellationToken = default)
    {
        var sortParam = query.SortField == BorrowingSortField.ExpectedReturnDate
            ? "expectedReturnDate"
            : "borrowedDate";
        var directionParam = query.SortDirection == SortDirection.Descending
            ? "desc"
            : "asc";

        var url = $"/api/v1/borrowings?status={query.StatusFilter}&sort={sortParam}&direction={directionParam}";
        if (!string.IsNullOrWhiteSpace(query.SearchText))
            url += $"&search={Uri.EscapeDataString(query.SearchText.Trim())}";

        return await SendAsync(
            () => _http.GetAsync(url, cancellationToken),
            async response =>
            {
                var dtos = await response.Content.ReadFromJsonAsync<List<ApiBorrowingDto>>(JsonOptions, cancellationToken);
                var list = (dtos ?? new()).Select(MapRecordDetails).ToList();
                return list;
            });
    }

    public async Task<ClientResult<List<BorrowingRecordDetails>>> GetStudentBorrowingHistoryAsync(int studentId, CancellationToken cancellationToken = default)
    {
        return await SendAsync(
            () => _http.GetAsync($"/api/v1/students/{studentId}/borrowings", cancellationToken),
            async response =>
            {
                var dtos = await response.Content.ReadFromJsonAsync<List<ApiBorrowingDto>>(JsonOptions, cancellationToken);
                var list = (dtos ?? new()).Select(MapRecordDetails).ToList();
                return list;
            });
    }

    public async Task<ClientResult<List<BorrowingRecordDetails>>> GetEquipmentBorrowingHistoryAsync(int equipmentId, CancellationToken cancellationToken = default)
    {
        return await SendAsync(
            () => _http.GetAsync($"/api/v1/equipment/{equipmentId}/borrowings", cancellationToken),
            async response =>
            {
                var dtos = await response.Content.ReadFromJsonAsync<List<ApiBorrowingDto>>(JsonOptions, cancellationToken);
                var list = (dtos ?? new()).Select(MapRecordDetails).ToList();
                return list;
            });
    }

    private static async Task<ClientResult<T>> SendAsync<T>(
        Func<Task<HttpResponseMessage>> sendFunc,
        Func<HttpResponseMessage, Task<T>> parseFunc,
        bool isMutating = false)
    {
        try
        {
            var response = await sendFunc();
            if (response.IsSuccessStatusCode)
            {
                var data = await parseFunc(response);
                return ClientResult<T>.Ok(data);
            }

            var errorMsg = await ReadErrorAsync(response);
            return ClientResult<T>.HttpError(response.StatusCode, errorMsg);
        }
        catch (TaskCanceledException) when (isMutating)
        {
            return ClientResult<T>.UnknownOutcome();
        }
        catch (IOException) when (isMutating)
        {
            return ClientResult<T>.UnknownOutcome();
        }
        catch (HttpRequestException)
        {
            return ClientResult<T>.Unreachable("Unable to reach the API server. Please ensure the API is running at the configured address and click Retry.");
        }
        catch (Exception ex)
        {
            return ClientResult<T>.Unreachable($"Network or transport failure: {ex.Message}");
        }
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync();
            if (!string.IsNullOrWhiteSpace(body))
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("message", out var msgProp) && msgProp.ValueKind == JsonValueKind.String)
                {
                    return msgProp.GetString() ?? $"HTTP {(int)response.StatusCode}";
                }
            }
        }
        catch
        {
            // Ignore parse errors from raw body
        }

        return response.StatusCode switch
        {
            HttpStatusCode.InternalServerError => "Server/Database error occurred. Please verify PostgreSQL and API status.",
            HttpStatusCode.NotFound => "The requested resource was not found.",
            HttpStatusCode.Conflict => "A business conflict prevented this operation.",
            HttpStatusCode.BadRequest => "Invalid request parameters or payload.",
            _ => $"Request failed with HTTP status {(int)response.StatusCode} ({response.ReasonPhrase})."
        };
    }

    private static Borrowing MapBorrowing(ApiBorrowingDto d)
    {
        var b = new Borrowing(
            d.Id,
            d.StudentId,
            d.EquipmentId,
            DateTime.Parse(d.BorrowedDate),
            DateTime.Parse(d.ExpectedReturnDate)
        );
        if (!string.IsNullOrWhiteSpace(d.ReturnedDate))
        {
            b.MarkAsReturned(DateTime.Parse(d.ReturnedDate));
        }
        return b;
    }

    private static BorrowingRecordDetails MapRecordDetails(ApiBorrowingDto d) =>
        new(
            d.Id,
            d.StudentId,
            d.StudentNumber ?? string.Empty,
            d.StudentName ?? string.Empty,
            d.EquipmentId,
            d.EquipmentCode ?? string.Empty,
            d.EquipmentName ?? string.Empty,
            DateTime.Parse(d.BorrowedDate),
            DateTime.Parse(d.ExpectedReturnDate),
            string.IsNullOrWhiteSpace(d.ReturnedDate) ? null : DateTime.Parse(d.ReturnedDate),
            Enum.TryParse<BorrowingStatus>(d.Status, true, out var parsedStatus) ? parsedStatus : BorrowingStatus.Active
        );

    private record ApiStudentDto(int Id, string StudentNumber, string FullName, string? Contact, bool IsEligible);
    private record ApiEquipmentDto(int Id, string EquipmentCode, string Name, string? Description, bool IsAvailable);
    private record ApiBorrowingDto(int Id, int StudentId, int EquipmentId, string BorrowedDate, string ExpectedReturnDate, string? ReturnedDate, string Status, string? StudentNumber, string? StudentName, string? EquipmentCode, string? EquipmentName);
    private record ApiCheckoutResponse(List<ApiBorrowingDto> Borrowings);
}
