namespace MedicalApi.Models;

// Названия ролей в одном месте: опечатка chiefDoctor вместо ChiefDoctor станет ошибкой компиляции, а не 403
public static class Roles
{
    public const string Patient = "Patient";
    public const string Registrator = "Registrator";
    public const string Doctor = "Doctor";
    public const string ChiefDoctor = "ChiefDoctor";

    // Для [Authorize(Roles = ...)]: запятая значит «или»
    public const string Staff = "Registrator,Doctor,ChiefDoctor";
    public const string RegistratorOrChief = "Registrator,ChiefDoctor";
    public const string DoctorOrChief = "Doctor,ChiefDoctor";
    public const string All = "Patient,Registrator,Doctor,ChiefDoctor";

    public static readonly string[] Allowed = { Patient, Registrator, Doctor, ChiefDoctor };
}
