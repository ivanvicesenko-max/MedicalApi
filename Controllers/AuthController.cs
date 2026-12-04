using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MedicalApi.Data;
using MedicalApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OtpNet;
using QRCoder;

namespace MedicalApi.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private const int MaxFailedLogins = 5;
    private const int LockMinutes = 15;
    private const string WrongCredentials = "Неверный логин или пароль";
    // Без 0/O и 1/I/L: регистратор диктует код, пациент переписывает его с бумажки
    private const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    // Слишком простые пароли, которые проходят правила длины, но подбираются первыми
    private static readonly string[] CommonPasswords =
    {
        "qwerty123!", "qwerty1234", "1234567890", "password123", "password1!", "1q2w3e4r5t",
        "qwertyuiop1", "a123456789", "1qaz2wsx3edc", "parol12345", "123qweasdzxc", "medicalapi1",
    };

    private readonly MedicalDbContext _db;
    private readonly IConfiguration _config;
    private readonly PasswordHasher<Account> _hasher = new PasswordHasher<Account>();
    private readonly PasswordHasher<Patient> _codeHasher = new PasswordHasher<Patient>();
    // Хеш для несуществующего логина: проверка займёт столько же времени, сколько настоящая
    private static readonly string DummyHash = new PasswordHasher<Account>().HashPassword(new Account(), "dummy-password-1");

    public AuthController(MedicalDbContext db, IConfiguration config)
    {
        _db = db;
        _config = config;
    }

    [AllowAnonymous]
    [HttpPost("register")]
    [ProducesResponseType<string>(StatusCodes.Status200OK)]
    [ProducesResponseType<string>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<string>> Register(RegisterRequest request)
    {
        string login = request.Login.Trim().ToLowerInvariant();
        string? error = ValidateLogin(login) ?? ValidatePassword(request.Password, login);
        if (error != null)
        {
            return BadRequest(error);
        }
        if (await _db.Accounts.AnyAsync(a => a.Login == login))
        {
            return BadRequest("Такой логин уже занят, выберите другой");
        }

        Account account = new Account { Login = login, Role = Roles.Patient };   // роль никогда не из запроса
        if (!string.IsNullOrWhiteSpace(request.Iin))
        {
            string iin = request.Iin.Trim();
            Patient? patient = await _db.Patients.FirstOrDefaultAsync(p => p.Iin == iin);
            if (patient == null)
            {
                return BadRequest("Карточки с таким ИИН нет. Сначала зарегистрируйтесь в регистратуре клиники");
            }
            if (await _db.Accounts.AnyAsync(a => a.PatientId == patient.Id))
            {
                return BadRequest("На эту карточку уже зарегистрирована учётная запись. Если это были не вы, обратитесь в регистратуру");
            }
            // ИИН не секрет: он в паспорте и в справках. Поэтому нужен ещё код, который регистратор
            // выдаёт лично в руки, посмотрев удостоверение личности
            if (patient.RegistrationCodeHash == null || patient.RegistrationCodeExpiresAt < DateTime.UtcNow)
            {
                return BadRequest("Код регистрации не выдан или истёк. Получите новый код в регистратуре клиники, с собой нужно удостоверение личности");
            }
            string code = (request.RegistrationCode ?? "").Trim().ToUpperInvariant();
            if (_codeHasher.VerifyHashedPassword(patient, patient.RegistrationCodeHash, code) == PasswordVerificationResult.Failed)
            {
                patient.RegistrationCodeAttempts++;
                if (patient.RegistrationCodeAttempts >= MaxFailedLogins)
                {
                    patient.RegistrationCodeHash = null;   // перебор: код сгорает, нужен новый из регистратуры
                }
                await _db.SaveChangesAsync();
                return BadRequest($"Неверный код регистрации. После {MaxFailedLogins} ошибок код перестаёт действовать и нужно получить новый в регистратуре");
            }
            patient.RegistrationCodeHash = null;   // код одноразовый
            account.PatientId = patient.Id;
        }

        account.PasswordHash = _hasher.HashPassword(account, request.Password);
        _db.Accounts.Add(account);
        await _db.SaveChangesAsync();
        return account.PatientId == null
            ? "Учётная запись создана. Роль сотрудника назначит главврач"
            : "Учётная запись создана и привязана к вашей карточке. Теперь можно войти";
    }

    [AllowAnonymous]
    [HttpPost("login")]
    [ProducesResponseType<string>(StatusCodes.Status200OK)]
    [ProducesResponseType<string>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<string>> Login(LoginRequest request)
    {
        string login = request.Login.Trim().ToLowerInvariant();
        Account? account = await _db.Accounts.FirstOrDefaultAsync(a => a.Login == login);
        if (account == null)
        {
            _hasher.VerifyHashedPassword(new Account(), DummyHash, request.Password);
            return Unauthorized(WrongCredentials);
        }

        if (account.LockedUntil > DateTime.UtcNow)
        {
            int minutes = (int)Math.Ceiling((account.LockedUntil.Value - DateTime.UtcNow).TotalMinutes);
            return Unauthorized($"Слишком много неудачных попыток. Попробуйте через {minutes} мин.");
        }

        if (_hasher.VerifyHashedPassword(account, account.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
        {
            await CountFailure(account);
            return Unauthorized(WrongCredentials);
        }

        if (account.TwoFactorSecret != null)
        {
            // Код обязателен всегда, когда 2FA включена. Если проверять его только когда он прислан,
            // запрос без поля code входит по одному паролю: баг 3 из задания 8
            if (string.IsNullOrWhiteSpace(request.Code))
            {
                return Unauthorized("Введите код из приложения-аутентификатора или резервный код");
            }
            if (!CheckSecondFactor(account, request.Code))
            {
                await CountFailure(account);   // иначе 6 цифр можно перебирать бесконечно
                return Unauthorized("Неверный код");
            }
        }

        // Проверяем после пароля: иначе любой узнает, что такая учётная запись есть и заблокирована
        if (account.IsBlocked)
        {
            return Unauthorized("Учётная запись заблокирована. Обратитесь к главврачу");
        }

        account.FailedLogins = 0;
        await _db.SaveChangesAsync();
        return CreateToken(account);
    }

    // Шаг 1 включения 2FA: сервер выдаёт секрет, но 2FA пока не включена.
    // Пароль ещё раз: с украденным токеном нельзя включить свою 2FA и запереть владельца
    [HttpPost("2fa/setup")]
    [ProducesResponseType<TwoFactorSetup>(StatusCodes.Status200OK)]
    [ProducesResponseType<string>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<TwoFactorSetup>> SetupTwoFactor(PasswordRequest request)
    {
        Account? account = await _db.Accounts.FindAsync(User.GetAccountId());
        if (account == null)
        {
            return NotFound();
        }
        string? error = await CheckPasswordAgain(account, request.Password);
        if (error != null)
        {
            return BadRequest(error);
        }

        // Пока секрет не подтверждён, он лежит отдельно. Действующая 2FA (если есть) работает как раньше:
        // так же меняют телефон, войдя по резервному коду
        account.PendingTwoFactorSecret = Base32Encoding.ToString(KeyGeneration.GenerateRandomKey(20));
        await _db.SaveChangesAsync();
        string uri = new OtpUri(OtpType.Totp, account.PendingTwoFactorSecret, account.Login, "MedicalApi").ToString();
        return new TwoFactorSetup(account.PendingTwoFactorSecret, uri);
    }

    // QR-код неподтверждённого секрета. Рисует сам сервер: онлайн-генератор увидел бы секрет
    [HttpGet("2fa/qr")]
    [Produces("image/png")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> GetTwoFactorQr()
    {
        Account? account = await _db.Accounts.FindAsync(User.GetAccountId());
        if (account?.PendingTwoFactorSecret == null)
        {
            return NotFound("Сначала получите секрет: POST /api/auth/2fa/setup");
        }
        string uri = new OtpUri(OtpType.Totp, account.PendingTwoFactorSecret, account.Login, "MedicalApi").ToString();
        using QRCodeData data = new QRCodeGenerator().CreateQrCode(uri, QRCodeGenerator.ECCLevel.Q);
        return File(new PngByteQRCode(data).GetGraphic(8), "image/png");
    }

    // Шаг 2: 2FA включается, только если пришёл верный код из приложения.
    // В ответе резервные коды: показываются один раз, в базе только хеши
    [HttpPost("2fa/confirm")]
    [ProducesResponseType<List<string>>(StatusCodes.Status200OK)]
    [ProducesResponseType<string>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<List<string>>> ConfirmTwoFactor(CodeRequest request)
    {
        Account? account = await _db.Accounts.FindAsync(User.GetAccountId());
        if (account == null)
        {
            return NotFound();
        }
        if (account.PendingTwoFactorSecret == null)
        {
            return BadRequest("Сначала получите секрет: POST /api/auth/2fa/setup");
        }
        Totp totp = new Totp(Base32Encoding.ToBytes(account.PendingTwoFactorSecret));
        if (!totp.VerifyTotp(request.Code.Trim(), out long step, VerificationWindow.RfcSpecifiedNetworkDelay))
        {
            return BadRequest("Код не подошёл. Проверьте, что секрет в приложении введён без ошибок и часы на телефоне идут точно, и пришлите новый код");
        }

        account.TwoFactorSecret = account.PendingTwoFactorSecret;
        account.PendingTwoFactorSecret = null;
        account.LastTotpStep = step;
        List<string> codes = new List<string>();
        for (int i = 0; i < 10; i++)
        {
            codes.Add(RandomNumberGenerator.GetString(CodeAlphabet, 10));
        }
        account.BackupCodeHashes = codes.Select(c => _hasher.HashPassword(account, c)).ToList();
        await _db.SaveChangesAsync();
        return codes.Select(c => c.Insert(5, "-")).ToList();
    }

    // Смена пароля: только со старым паролем. Старые токены перестают работать, в ответе новый
    [HttpPost("password")]
    [ProducesResponseType<string>(StatusCodes.Status200OK)]
    [ProducesResponseType<string>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<string>> ChangePassword(ChangePasswordRequest request)
    {
        Account? account = await _db.Accounts.FindAsync(User.GetAccountId());
        if (account == null)
        {
            return NotFound();
        }
        string? error = await CheckPasswordAgain(account, request.OldPassword)
            ?? ValidatePassword(request.NewPassword, account.Login);
        if (error != null)
        {
            return BadRequest(error);
        }
        if (request.NewPassword == request.OldPassword)
        {
            return BadRequest("Новый пароль должен отличаться от старого");
        }
        account.PasswordHash = _hasher.HashPassword(account, request.NewPassword);
        account.TokenVersion++;
        await _db.SaveChangesAsync();
        return CreateToken(account);
    }

    // Пароль ещё раз внутри сессии. Неверный считается неудачной попыткой, как при входе:
    // иначе с украденным токеном можно перебирать пароль без блокировки
    private async Task<string?> CheckPasswordAgain(Account account, string password)
    {
        if (account.LockedUntil > DateTime.UtcNow)
        {
            return "Слишком много неудачных попыток, попробуйте позже";
        }
        if (_hasher.VerifyHashedPassword(account, account.PasswordHash, password) == PasswordVerificationResult.Failed)
        {
            await CountFailure(account);
            return "Неверный пароль";
        }
        return null;
    }

    private async Task CountFailure(Account account)
    {
        account.FailedLogins++;
        if (account.FailedLogins >= MaxFailedLogins)
        {
            account.LockedUntil = DateTime.UtcNow.AddMinutes(LockMinutes);
            account.FailedLogins = 0;
        }
        // Без SaveChanges счётчик меняется только в памяти и пропадает после ответа: баг 1 из задания 8
        await _db.SaveChangesAsync();
    }

    // Код из приложения (6 цифр) или неиспользованный резервный код (10 символов, дефис можно не писать)
    private bool CheckSecondFactor(Account account, string code)
    {
        code = code.Replace(" ", "").Replace("-", "").ToUpperInvariant();
        if (code.Length == 6 && code.All(char.IsAsciiDigit))
        {
            Totp totp = new Totp(Base32Encoding.ToBytes(account.TwoFactorSecret!));
            // step > LastTotpStep: подсмотренный код нельзя использовать второй раз, пока он ещё действует
            if (totp.VerifyTotp(code, out long step, VerificationWindow.RfcSpecifiedNetworkDelay)
                && (account.LastTotpStep == null || step > account.LastTotpStep))
            {
                account.LastTotpStep = step;
                return true;
            }
            return false;
        }
        if (code.Length != 10)
        {
            return false;
        }
        foreach (string hash in account.BackupCodeHashes)
        {
            if (_hasher.VerifyHashedPassword(account, hash, code) != PasswordVerificationResult.Failed)
            {
                account.BackupCodeHashes = account.BackupCodeHashes.Where(h => h != hash).ToList();   // одноразовый
                return true;
            }
        }
        return false;
    }

    // Логин приводим к нижнему регистру до проверки: aibek и Aibek это один человек
    private static string? ValidateLogin(string login)
    {
        if (!Regex.IsMatch(login, "^[a-z][a-z0-9._-]{2,31}$"))
        {
            return "Логин: от 3 до 32 символов, латинские буквы, цифры, точка, дефис или подчёркивание, первая буква латинская. "
                + "Большие и маленькие буквы не различаются. Например: aibek.asanov";
        }
        return null;
    }

    private static string? ValidatePassword(string password, string login)
    {
        if (password.Length < 10)
        {
            return "Пароль должен быть не короче 10 символов. Удобно взять фразу из нескольких слов с цифрой";
        }
        if (password.Length > 128)
        {
            return "Пароль должен быть не длиннее 128 символов";
        }
        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit))
        {
            return "В пароле должны быть и буквы, и цифры";
        }
        if (password.Contains(login, StringComparison.OrdinalIgnoreCase))
        {
            return "Пароль не должен содержать логин";
        }
        if (CommonPasswords.Contains(password.ToLowerInvariant()))
        {
            return "Этот пароль слишком распространённый, его подберут первым. Придумайте другой";
        }
        if (password.Distinct().Count() < 5)
        {
            return "В пароле слишком много повторяющихся символов. Используйте хотя бы 5 разных";
        }
        return null;
    }

    private string CreateToken(Account account)
    {
        Dictionary<string, object> claims = new Dictionary<string, object>
        {
            ["sub"] = account.Id.ToString(),
            ["role"] = account.Role,
            ["ver"] = account.TokenVersion,   // сверяется с базой при каждом запросе, см. Program.cs
        };
        if (account.PatientId != null)
        {
            claims["patientId"] = account.PatientId.Value;
        }

        SymmetricSecurityKey key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_config["Jwt:Key"]!));
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Claims = claims,
            Issuer = "MedicalApi",
            Audience = "MedicalApi",
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
        });
    }
}

public record TwoFactorSetup(string Secret, string OtpAuthUri);
