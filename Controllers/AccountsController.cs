using MedicalApi.Data;
using MedicalApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MedicalApi.Controllers;

// Управление учётными записями: только главврач
[Authorize(Roles = Roles.ChiefDoctor)]
[ApiController]
[Route("api/[controller]")]
public class AccountsController : ControllerBase
{
    private readonly MedicalDbContext _db;

    public AccountsController(MedicalDbContext db)
    {
        _db = db;
    }

    // Список без хешей и секретов: только то, что нужно, чтобы назначить роль или заблокировать
    [HttpGet]
    public async Task<List<AccountInfo>> GetAll()
    {
        return await _db.Accounts
            .OrderBy(a => a.Id)
            .Select(a => new AccountInfo(a.Id, a.Login, a.Role, a.PatientId, a.IsBlocked, a.TwoFactorSecret != null))
            .ToListAsync();
    }

    [HttpPut("{id}/role")]
    [ProducesResponseType<AccountInfo>(StatusCodes.Status200OK)]
    [ProducesResponseType<string>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AccountInfo>> SetRole(int id, RoleRequest request)
    {
        if (!Roles.Allowed.Contains(request.Role))
        {
            return BadRequest($"Роль может быть только одной из: {string.Join(", ", Roles.Allowed)}. Большие и маленькие буквы важны");
        }
        // Главврач не меняет роль сам себе. Так в клинике всегда остаётся хотя бы один главврач:
        // снять роль с главврача может только другой главврач
        if (id == User.GetAccountId())
        {
            return BadRequest("Нельзя менять роль самому себе. Попросите другого главврача");
        }
        Account? account = await _db.Accounts.FindAsync(id);
        if (account == null)
        {
            return NotFound();
        }
        account.Role = request.Role;
        account.TokenVersion++;   // старый токен со старой ролью больше не работает
        await _db.SaveChangesAsync();
        return new AccountInfo(account.Id, account.Login, account.Role, account.PatientId, account.IsBlocked, account.TwoFactorSecret != null);
    }

    // Блокировка, например уволенного сотрудника. Тело: true заблокировать, false разблокировать.
    // Его токен перестаёт работать сразу: Program.cs проверяет IsBlocked при каждом запросе
    [HttpPut("{id}/blocked")]
    [ProducesResponseType<AccountInfo>(StatusCodes.Status200OK)]
    [ProducesResponseType<string>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AccountInfo>> SetBlocked(int id, [FromBody] bool blocked)
    {
        if (id == User.GetAccountId())
        {
            return BadRequest("Нельзя заблокировать самого себя");
        }
        Account? account = await _db.Accounts.FindAsync(id);
        if (account == null)
        {
            return NotFound();
        }
        account.IsBlocked = blocked;
        account.TokenVersion++;
        await _db.SaveChangesAsync();
        return new AccountInfo(account.Id, account.Login, account.Role, account.PatientId, account.IsBlocked, account.TwoFactorSecret != null);
    }
}

public record AccountInfo(int Id, string Login, string Role, int? PatientId, bool IsBlocked, bool TwoFactorEnabled);
