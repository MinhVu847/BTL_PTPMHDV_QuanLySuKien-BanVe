using System.Text.RegularExpressions;

namespace EventTicketing.Shared.Web;

/// <summary>Gom lỗi nhập liệu theo từng trường, rồi ném một lần lỗi 400 có danh sách "errors".</summary>
public sealed class ValidationErrors
{
    private static readonly Regex EmailRx = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);
    private static readonly Regex PhoneRx = new(@"^[0-9+\-\s]{8,20}$", RegexOptions.Compiled);

    private readonly Dictionary<string, List<string>> _errors = new();

    public ValidationErrors Add(string field, string message)
    {
        if (!_errors.TryGetValue(field, out var list)) _errors[field] = list = new List<string>();
        list.Add(message);
        return this;
    }

    public ValidationErrors Required(string field, string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) Add(field, "Không được để trống.");
        else if (value.Trim().Length > maxLength) Add(field, $"Tối đa {maxLength} ký tự.");
        return this;
    }

    public ValidationErrors Email(string field, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) Add(field, "Không được để trống.");
        else if (value.Trim().Length > 256 || !EmailRx.IsMatch(value.Trim())) Add(field, "Email không đúng định dạng.");
        return this;
    }

    /// <summary>Mật khẩu: 8 đến 72 ký tự (giới hạn của BCrypt), có ít nhất một chữ và một số.</summary>
    public ValidationErrors Password(string field, string? value)
    {
        if (string.IsNullOrEmpty(value)) Add(field, "Không được để trống.");
        else if (value.Length < 8 || value.Length > 72) Add(field, "Mật khẩu từ 8 đến 72 ký tự.");
        else if (!value.Any(char.IsLetter) || !value.Any(char.IsDigit)) Add(field, "Mật khẩu phải có cả chữ và số.");
        return this;
    }

    /// <summary>Số điện thoại có thể bỏ trống.</summary>
    public ValidationErrors Phone(string field, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) && !PhoneRx.IsMatch(value.Trim()))
            Add(field, "Số điện thoại không hợp lệ.");
        return this;
    }

    public void ThrowIfAny()
    {
        if (_errors.Count == 0) return;
        throw new BadRequestApiException("Một số trường không hợp lệ.",
            _errors.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray()));
    }
}
