namespace MedicalApi.Models;

// Отдельные классы запросов, а не Account: в Account есть поля, которые клиент присылать не должен.
// Поэтому "role": "ChiefDoctor" в теле регистрации просто некуда положить, он отбрасывается

public class LoginRequest
{
    public string Login { get; set; } = "";
    public string Password { get; set; } = "";
    public string? Code { get; set; }   // код 2FA из приложения или резервный код
}

public class RegisterRequest
{
    public string Login { get; set; } = "";
    public string Password { get; set; } = "";
    // Пациент: ИИН из карточки и одноразовый код, который выдал регистратор.
    // Сотрудник: оба поля пустые, роль потом назначит главврач
    public string? Iin { get; set; }
    public string? RegistrationCode { get; set; }
}

public class PasswordRequest
{
    public string Password { get; set; } = "";
}

public class CodeRequest
{
    public string Code { get; set; } = "";
}

public class ChangePasswordRequest
{
    public string OldPassword { get; set; } = "";
    public string NewPassword { get; set; } = "";
}

public class RoleRequest
{
    public string Role { get; set; } = "";
}
