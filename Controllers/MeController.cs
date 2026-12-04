using MedicalApi.Data;
using MedicalApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MedicalApi.Controllers;

// «Мои данные» для пациента. id в адресе нет совсем: номер карточки только из токена, IDOR невозможен
[Authorize(Roles = Roles.Patient)]
[ApiController]
[Route("api/me")]
public class MeController : ControllerBase
{
    private readonly MedicalDbContext _db;

    public MeController(MedicalDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    [ProducesResponseType<Patient>(StatusCodes.Status200OK)]
    [ProducesResponseType<string>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<Patient>> GetMyCard()
    {
        int? patientId = User.GetPatientId();
        Patient? patient = await _db.Patients.FirstOrDefaultAsync(p => p.Id == patientId);
        if (patient == null)
        {
            return NotFound("К учётной записи не привязана карточка пациента");
        }
        return patient;
    }

    [HttpGet("spravki")]
    public async Task<List<Spravka>> GetMySpravki()
    {
        int? patientId = User.GetPatientId();
        return await _db.Spravki.Where(s => s.PatientId == patientId).OrderBy(s => s.IssueDate).ToListAsync();
    }

    [HttpGet("appointments")]
    public async Task<List<Appointment>> GetMyAppointments()
    {
        int? patientId = User.GetPatientId();
        return await _db.Appointments.Where(a => a.PatientId == patientId).OrderBy(a => a.StartTime).ToListAsync();
    }
}
