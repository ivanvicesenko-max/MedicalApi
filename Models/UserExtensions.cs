using System.Security.Claims;

namespace MedicalApi.Models;

// Кто делает запрос, берём только из токена: адрес и тело запроса человек пишет сам
public static class UserExtensions
{
    // id учётной записи (поле sub). Не путать с номером карточки пациента: это баг 2 из задания 8
    public static int GetAccountId(this ClaimsPrincipal user)
    {
        return int.Parse(user.FindFirst("sub")!.Value);
    }

    // номер карточки пациента (поле patientId), null у сотрудников и у учётных записей без карточки
    public static int? GetPatientId(this ClaimsPrincipal user)
    {
        return int.TryParse(user.FindFirst("patientId")?.Value, out int id) ? id : null;
    }

    // Проверка владельца против IDOR: пациенту только своя карточка, сотрудникам любая.
    // Роли сотрудников уже проверил [Authorize(Roles = ...)] на методе
    public static bool CanAccessPatient(this ClaimsPrincipal user, int patientId)
    {
        return !user.IsInRole(Roles.Patient) || user.GetPatientId() == patientId;
    }
}
