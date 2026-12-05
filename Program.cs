using System.Text;
using MedicalApi.Data;
using MedicalApi.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<MedicalDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("Medical")));

builder.Services.AddControllers();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = "MedicalApi",
            ValidAudience = "MedicalApi",
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"]!)),
            NameClaimType = "sub",
            RoleClaimType = "role",
            // По умолчанию 5 минут запаса: токен на 1 минуту работал бы 6. Запас нужен, когда токены
            // выдаёт один сервер, а проверяет другой с отстающими часами. У нас выдаёт и проверяет один
            ClockSkew = TimeSpan.Zero,
        };
        // Подпись говорит только, что токен выдали мы. Отзыв проверяем по базе: заблокированный сотрудник,
        // сменённая роль или пароль, и старый токен сразу перестаёт работать, не дожидаясь exp
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                MedicalDbContext db = context.HttpContext.RequestServices.GetRequiredService<MedicalDbContext>();
                int.TryParse(context.Principal?.FindFirst("sub")?.Value, out int accountId);
                Account? account = await db.Accounts.FindAsync(accountId);
                if (account == null || account.IsBlocked || context.Principal?.FindFirst("ver")?.Value != account.TokenVersion.ToString())
                {
                    context.Fail("Токен отозван: учётная запись заблокирована или изменилась роль или пароль. Войдите заново");
                }
            },
        };
    });

// Закрыто по умолчанию: метод без атрибутов требует входа. Открываем явно через [AllowAnonymous]
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

// Кнопка Authorize в Swagger. На защиту не влияет, только сообщает Swagger, что API принимает токен
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, context, cancellationToken) =>
    {
        // Без адреса сервера Swagger шлёт запросы туда же, откуда открыт. Иначе в Codespaces
        // он подставляет http://localhost:5036, и браузер получает Failed to fetch
        document.Servers = new List<OpenApiServer>();
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
        };
        document.SecurityRequirements.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" },
            }] = new List<string>(),
        });
        return Task.CompletedTask;
    });
});

var app = builder.Build();

// Swagger включён всегда, в любом режиме запуска: это учебный проект, и без Swagger
// в Codespaces открывается только пустая белая страница
app.MapOpenApi().AllowAnonymous();
app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json","v1"));

// Главная страница сразу ведёт в Swagger, чтобы не дописывать /swagger к адресу вручную
app.MapGet("/", () => Results.Redirect("/swagger")).AllowAnonymous().ExcludeFromDescription();

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();
