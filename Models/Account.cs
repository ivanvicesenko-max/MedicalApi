namespace MedicalApi.Models;

public class Account
{
    public int Id { get; set; }
    // Логин хранится в нижнем регистре: aibek и Aibek это одна учётная запись
    public string Login { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = Roles.Patient;
    public int? PatientId { get; set; }            // для пациента: номер его карточки в Patients
    public int FailedLogins { get; set; }          // неудачных попыток подряд: пароль или код 2FA
    public DateTime? LockedUntil { get; set; }     // вход заблокирован до этого времени
    public string? TwoFactorSecret { get; set; }   // подтверждённый секрет 2FA, null если 2FA выключена
    public string? PendingTwoFactorSecret { get; set; }  // секрет выдан, но ещё не подтверждён кодом
    public long? LastTotpStep { get; set; }        // шаг времени последнего принятого кода: один код нельзя использовать дважды
    public List<string> BackupCodeHashes { get; set; } = new List<string>();  // резервные коды 2FA, хешами
    public bool IsBlocked { get; set; }            // главврач заблокировал учётную запись
    // Меняется при смене роли, пароля или блокировке. Старые токены с другой версией сервер не принимает
    public int TokenVersion { get; set; }
}
