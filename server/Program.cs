using System;
using System.IdentityModel.Tokens.Jwt;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Text;
using System.Collections.Generic;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.SignalR;

var builder = WebApplication.CreateBuilder(args);

string dbPath;
try
{
    var appDataPath = Path.Combine(builder.Environment.ContentRootPath, "App_Data");
    Directory.CreateDirectory(appDataPath);
    dbPath = Path.Combine(appDataPath, "messenger.db");
}
catch
{
    dbPath = Path.Combine(Path.GetTempPath(), "messenger.db");
}

var uploadsPath = Path.Combine(builder.Environment.ContentRootPath, "wwwroot", "uploads");
Directory.CreateDirectory(uploadsPath);

var jwtKey = builder.Configuration["MESSENGER_JWT_KEY"];
if (string.IsNullOrWhiteSpace(jwtKey))
{
    jwtKey = "CHANGE_THIS_DEV_ONLY_KEY_32_CHARS_MINIMUM";
}

var jwtIssuer = builder.Configuration["MESSENGER_JWT_ISSUER"] ?? "MessengerServer";
var jwtAudience = builder.Configuration["MESSENGER_JWT_AUDIENCE"] ?? "MessengerClient";

builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite($"Data Source={dbPath}"));
builder.Services.AddHttpClient();
builder.Services.AddSignalR();
builder.Services.AddSingleton<ISmsSender, SmsFlySender>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = jwtIssuer,
        ValidateAudience = true,
        ValidAudience = jwtAudience,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = key,
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = ClaimTypes.Name,
        RoleClaimType = ClaimTypes.Role
    };
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            var token = context.Request.Query["access_token"];
            var path = context.HttpContext.Request.Path;
            if (!string.IsNullOrWhiteSpace(token) && path.StartsWithSegments("/chat"))
            {
                context.Token = token;
            }
            return Task.CompletedTask;
        }
    };
});

builder.Services.AddAuthorization();
builder.Services.AddCors(options =>
{
    options.AddPolicy("open", policy => policy.SetIsOriginAllowed(_ => true).AllowAnyHeader().AllowAnyMethod().AllowCredentials());
});
builder.Services.AddHostedService<FileCleanupService>();
builder.Services.AddAntiforgery();

var app = builder.Build();

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(Path.Combine(builder.Environment.ContentRootPath, "wwwroot")),
    RequestPath = ""
});

app.UseCors("open");
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.Migrate(); 
}
// --- ИНИЦИАЛИЗАЦИЯ DEVELOPER АККАУНТА ---
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var adminPhone = "+380966666666"; 
    var admin = await db.Users.FirstOrDefaultAsync(u => u.PhoneNumber == adminPhone);

    if (admin == null)
    {
        var (hash, salt) = AppHelpers.HashPassword("gfdgdfgdv_3249gfkjd_32948dsfASFJ_V"); 
        admin = new User
        {
            PhoneNumber = adminPhone,
            Username = "Developer",
            PasswordHash = hash,
            PasswordSalt = salt,
            AvatarUrl = "http://178.104.43.126/icons/developer.png" 
        };
        db.Users.Add(admin);
        await db.SaveChangesAsync();
        Console.WriteLine("[ADMIN] Аккаунт Developer создан.");

    }

// 2. Создаем аккаунт @Update (Приемник для триггера рассылки)
    var updatePhone = "+380955555555"; 
    var updateAcc = await db.Users.FirstOrDefaultAsync(u => u.PhoneNumber == updatePhone);

    if (updateAcc == null)
    {
        var (hash, salt) =
            AppHelpers.HashPassword(
                "gfdgdfgdv_3249gfkjd_32948dsfASFJ_V2"); 
        updateAcc = new User
        {
            PhoneNumber = updatePhone,
            Username = "Update",
            PasswordHash = hash,
            PasswordSalt = salt,
            AvatarUrl = "http://178.104.43.126/icons/update_icon.png" 
        };
        db.Users.Add(updateAcc);
        await db.SaveChangesAsync();
        Console.WriteLine("[SYSTEM] Аккаунт @Update успешно создан.");
    }
}

app.MapHub<ChatHub>("/chat").RequireAuthorization();

app.MapGet("/check-phone/{phone}", async (string phone, AppDbContext db) =>
{
    try {
        var normalizedPhone = AppHelpers.NormalizePhone(phone);
        var exists = await db.Users.AnyAsync(u => u.PhoneNumber == normalizedPhone);
        return Results.Ok(new { exists });
    } catch (ArgumentException ex) {
        return Results.BadRequest(new ApiError(ex.Message));
    }
});

app.MapPost("/register", async (RegReq req, AppDbContext db, ISmsSender smsSender) =>
{
    try {
        var phone = AppHelpers.NormalizePhone(req.PhoneNumber);
        if (await db.Users.AnyAsync(u => u.PhoneNumber == phone)) return Results.BadRequest(new ApiError("Номер уже зареєстрований."));
        var recentCodeExists = await db.PhoneVerifications.AnyAsync(v => v.PhoneNumber == phone && !v.IsUsed && v.CreatedAtUtc >= DateTime.UtcNow.AddSeconds(-45));
        if (recentCodeExists) return Results.BadRequest(new ApiError("Новий код можна запросити трохи пізніше."));
        var code = RandomNumberGenerator.GetInt32(1000, 10000).ToString();
        var oldCodes = await db.PhoneVerifications.Where(v => v.PhoneNumber == phone && !v.IsUsed).ToListAsync();
        foreach (var item in oldCodes) item.IsUsed = true;
        db.PhoneVerifications.Add(new PhoneVerification {
            PhoneNumber = phone,
            CodeHash = AppHelpers.ComputeSha256(code),
            CreatedAtUtc = DateTime.UtcNow,
            ExpiresAtUtc = DateTime.UtcNow.AddMinutes(5),
            AttemptsLeft = 5,
            IsUsed = false
        });
        await db.SaveChangesAsync();
        await smsSender.SendAsync(phone, $"Ваш код: {code}");
        return Results.Ok(new ApiMessage("Код відправлено."));
    } catch (Exception ex) { return Results.BadRequest(new ApiError(ex.Message)); }
});

app.MapPost("/verify", async (VerifyReq req, AppDbContext db) =>
{
    try {
        var phone = AppHelpers.NormalizePhone(req.PhoneNumber);
        if (!AppHelpers.IsValidPassword(req.Password)) return Results.BadRequest(new ApiError("Пароль має бути від 8 символів."));
        var verification = await db.PhoneVerifications.Where(v => v.PhoneNumber == phone && !v.IsUsed).OrderByDescending(v => v.CreatedAtUtc).FirstOrDefaultAsync();
        if (verification is null) return Results.BadRequest(new ApiError("Спочатку запросіть код."));
        if (AppHelpers.ComputeSha256(req.Code) != verification.CodeHash) {
            verification.AttemptsLeft--;
            if (verification.AttemptsLeft <= 0) verification.IsUsed = true;
            await db.SaveChangesAsync();
            return Results.BadRequest(new ApiError("Невірний код."));
        }
        verification.IsUsed = true;
        var username = await AppHelpers.GenerateUniqueUsernameAsync(db);
        var (passwordHash, passwordSalt) = AppHelpers.HashPassword(req.Password);
        var user = new User { PhoneNumber = phone, PasswordHash = passwordHash, PasswordSalt = passwordSalt, Username = username };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var token = CreateToken(user, jwtKey, jwtIssuer, jwtAudience);
        return Results.Ok(new AuthResponse(user.Id, user.Username ?? "", user.PhoneNumber, token, user.AvatarUrl));
    } catch (Exception ex) { return Results.BadRequest(new ApiError(ex.Message)); }
});

app.MapPost("/login", async (LoginReq req, AppDbContext db) =>
{
    try {
        var phone = AppHelpers.NormalizePhone(req.PhoneNumber);
        var user = await db.Users.FirstOrDefaultAsync(u => u.PhoneNumber == phone);
        if (user is null || !AppHelpers.VerifyPassword(req.Password, user.PasswordHash, user.PasswordSalt)) return Results.BadRequest(new ApiError("Невірний номер або пароль."));
        var token = CreateToken(user, jwtKey, jwtIssuer, jwtAudience);
        return Results.Ok(new AuthResponse(user.Id, user.Username ?? "", user.PhoneNumber, token, user.AvatarUrl));
    } catch (Exception ex) { return Results.BadRequest(new ApiError(ex.Message)); }
});

app.MapGet("/me", async (ClaimsPrincipal user, AppDbContext db) =>
{
    var myId = GetRequiredUserId(user);
    var me = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == myId);
    return me is null ? Results.NotFound() : Results.Ok(new { me.Id, Username = me.Username, Phone = me.PhoneNumber, AvatarUrl = me.AvatarUrl, me.HidePhoneNumber });
}).RequireAuthorization();

app.MapPost("/update-privacy", async (UpdatePrivacyReq req, ClaimsPrincipal user, AppDbContext db, IHubContext<ChatHub> hubContext) =>
{
    var me = GetRequiredUserId(user);
    var currentUser = await db.Users.FindAsync(me);
    if (currentUser is null) return Results.NotFound(new ApiError("Користувача не знайдено."));
    
    currentUser.HidePhoneNumber = req.HidePhoneNumber;
    await db.SaveChangesAsync();

    var phoneToSend = req.HidePhoneNumber ? "Приховано" : currentUser.PhoneNumber;
    await hubContext.Clients.All.SendAsync("UserPrivacyChanged", me, req.HidePhoneNumber, phoneToSend);

    return Results.Ok(new ApiMessage("Налаштування приватності збережено."));
}).RequireAuthorization();

app.MapPost("/upload-avatar", async (IFormFile file, ClaimsPrincipal user, AppDbContext db, HttpContext context, IHubContext<ChatHub> hubContext) =>
{
    if (file == null || file.Length == 0) return Results.BadRequest("Файл пуст.");
    var myId = GetRequiredUserId(user);
    var targetPath = Path.Combine(builder.Environment.ContentRootPath, "wwwroot", "uploads");
    var ext = Path.GetExtension(file.FileName);
    var newFileName = $"avatar_{myId}_{Guid.NewGuid():N}{ext}";
    var filePath = Path.Combine(targetPath, newFileName);
    using (var stream = new FileStream(filePath, FileMode.Create)) await file.CopyToAsync(stream);
    var dbUser = await db.Users.FindAsync(myId);
    if (dbUser != null) {
        var baseUrl = Environment.GetEnvironmentVariable("PUBLIC_BASE_URL") ?? $"http://{context.Request.Host}";
        dbUser.AvatarUrl = $"{baseUrl}/uploads/{newFileName}";
        await db.SaveChangesAsync();
        await hubContext.Clients.All.SendAsync("UserAvatarChanged", myId, dbUser.AvatarUrl);
    }
    return Results.Ok(new { url = dbUser?.AvatarUrl });
}).RequireAuthorization().DisableAntiforgery();

app.MapPost("/upload", async (IFormFile file, ClaimsPrincipal user, HttpContext context) =>
{
    if (file == null || file.Length == 0) return Results.BadRequest();
    var myId = GetRequiredUserId(user);
    var targetPath = Path.Combine(builder.Environment.ContentRootPath, "wwwroot", "uploads");
    var ext = Path.GetExtension(file.FileName);
    var newFileName = $"file_{myId}_{Guid.NewGuid():N}{ext}";
    var filePath = Path.Combine(targetPath, newFileName);
    using (var stream = new FileStream(filePath, FileMode.Create)) await file.CopyToAsync(stream);
    var baseUrl = Environment.GetEnvironmentVariable("PUBLIC_BASE_URL") ?? $"http://{context.Request.Host}";
    return Results.Ok(new { url = $"{baseUrl}/uploads/{newFileName}" });
}).RequireAuthorization().DisableAntiforgery();

app.MapGet("/my-chats", async (ClaimsPrincipal user, AppDbContext db) =>
{
    var me = GetRequiredUserId(user);
    var adminPhone = "+380966666666";
    var admin = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.PhoneNumber == adminPhone);

    var partnerIds = await db.Messages
        .Where(m => m.SenderId == me || m.ReceiverId == me)
        .Select(m => m.SenderId == me ? m.ReceiverId : m.SenderId)
        .Where(id => id != me).Distinct().ToListAsync();

    // Если админа нет в списке контактов — добавляем его принудительно
    if (admin != null && !partnerIds.Contains(admin.Id) && me != admin.Id)
    {
        partnerIds.Insert(0, admin.Id);
    }

    var result = new List<object>();
    foreach (var partnerId in partnerIds) {
        var partner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == partnerId);
        if (partner == null) continue;
        
        var lastMsg = await db.Messages.AsNoTracking()
            .Where(m => ((m.SenderId == me && m.ReceiverId == partnerId) && !m.DeletedForSender) || 
                        ((m.SenderId == partnerId && m.ReceiverId == me) && !m.DeletedForReceiver))
            .OrderByDescending(m => m.CreatedAtUtc).FirstOrDefaultAsync();

        // СЧИТАЕМ НЕПРОЧИТАННЫЕ
        var unreadCount = await db.Messages.AsNoTracking()
            .CountAsync(m => m.SenderId == partnerId && m.ReceiverId == me && !m.IsRead && !m.DeletedForReceiver);

        result.Add(new {
            TargetUserId = partner.Id,
            TargetUsername = partner.Username ?? "User",
            TargetAvatarUrl = partner.AvatarUrl,
            TargetPhone = partner.HidePhoneNumber ? "Приховано" : partner.PhoneNumber,
            IsOnline = partner.IsOnline,
            LastSeenUtc = partner.LastSeenUtc,
            LastMessage = lastMsg?.Text ?? (partner.Id == admin?.Id ? "Ласкаво просимо до Perpetual Beta!" : "Немає повідомлень"),
            LastMessageTime = lastMsg?.CreatedAtUtc, // ОТПРАВЛЯЕМ ВРЕМЯ ПОСЛЕДНЕГО СООБЩЕНИЯ
            UnreadCount = unreadCount // ОТПРАВЛЯЕМ СЧЕТЧИК
        });
    }
    
    // Сортируем: чаты с новыми сообщениями будут всегда сверху
    result = result.OrderByDescending(r => ((dynamic)r).LastMessageTime ?? DateTime.MinValue).ToList();
    
    return Results.Ok(result);
}).RequireAuthorization();

app.MapGet("/history", async (int target, ClaimsPrincipal user, AppDbContext db) =>
{
    var me = GetRequiredUserId(user);
    var messages = await db.Messages.AsNoTracking()
        .Where(m => (m.SenderId == me && m.ReceiverId == target) || (m.SenderId == target && m.ReceiverId == me))
        .OrderBy(m => m.CreatedAtUtc)
        .Select(m => new MsgDto(m.Id, m.SenderId, m.ReceiverId, m.Text, m.CreatedAtUtc, m.IsRead)) 
        .ToListAsync();
    return Results.Ok(messages);
}).RequireAuthorization();

app.MapGet("/search/{username}", async (string username, ClaimsPrincipal user, AppDbContext db) =>
{
    var myId = GetRequiredUserId(user);
    var query = username.Replace("@", "").Trim();
    if (string.IsNullOrWhiteSpace(query)) return Results.BadRequest(new ApiError("Порожній пошуковий запит."));
    var found = await db.Users.AsNoTracking().Where(u => u.Id != myId && u.Username != null && EF.Functions.Like(u.Username!, $"{query}%")).OrderBy(u => u.Username).Select(u => new {
        Id = u.Id,
        Username = u.Username ?? "",
        Phone = u.HidePhoneNumber ? "Приховано" : u.PhoneNumber,
        AvatarUrl = u.AvatarUrl,
        IsOnline = u.IsOnline,
        LastSeenUtc = u.LastSeenUtc
    }).FirstOrDefaultAsync();
    return found is null ? Results.NotFound() : Results.Ok(found);
}).RequireAuthorization();

app.MapPost("/change-username", async (ChangeUsernameReq req, ClaimsPrincipal user, AppDbContext db, IHubContext<ChatHub> hubContext) =>
{
    var me = GetRequiredUserId(user);
    var currentUser = await db.Users.FirstOrDefaultAsync(u => u.Id == me);
    if (currentUser is null) return Results.NotFound(new ApiError("Користувача не знайдено."));
    var newUsername = req.NewUsername.Replace("@", "").Trim();
    if (!AppHelpers.IsValidUsername(newUsername)) return Results.BadRequest(new ApiError("Username має містити 3-24 символи."));
    var usernameTaken = await db.Users.AnyAsync(u => u.Id != me && u.Username != null && u.Username.ToLower() == newUsername.ToLower());
    if (usernameTaken) return Results.BadRequest(new ApiError("Цей username вже зайнятий."));
    currentUser.Username = newUsername;
    await db.SaveChangesAsync();
    await hubContext.Clients.All.SendAsync("UserNameChanged", me, newUsername);
    return Results.Ok(new ApiMessage("Username оновлено."));
}).RequireAuthorization();

app.MapPost("/block", async (BlockReq req, ClaimsPrincipal user, AppDbContext db) =>
{
    var me = GetRequiredUserId(user);
    if (req.TargetUserId == me) return Results.BadRequest(new ApiError("Не можна заблокувати себе."));
    var targetExists = await db.Users.AnyAsync(u => u.Id == req.TargetUserId);
    if (!targetExists) return Results.NotFound(new ApiError("Користувача не знайдено."));
    if (!await db.Blocks.AnyAsync(b => b.BlockerId == me && b.BlockedId == req.TargetUserId))
    {
        db.Blocks.Add(new Block { BlockerId = me, BlockedId = req.TargetUserId });
        await db.SaveChangesAsync();
    }
    return Results.Ok(new ApiMessage("Користувача заблоковано."));
}).RequireAuthorization();

app.MapPost("/unblock", async (BlockReq req, ClaimsPrincipal user, AppDbContext db) =>
{
    var me = GetRequiredUserId(user);
    var block = await db.Blocks.FirstOrDefaultAsync(b => b.BlockerId == me && b.BlockedId == req.TargetUserId);
    if (block is not null) { db.Blocks.Remove(block); await db.SaveChangesAsync(); }
    return Results.Ok(new ApiMessage("Користувача розблоковано."));
}).RequireAuthorization();

app.MapGet("/check-block", async (int targetId, ClaimsPrincipal user, AppDbContext db) =>
{
    var me = GetRequiredUserId(user);
    return Results.Ok(new CheckBlockResponse(await db.Blocks.AnyAsync(b => b.BlockerId == targetId && b.BlockedId == me), await db.Blocks.AnyAsync(b => b.BlockerId == me && b.BlockedId == targetId)));
}).RequireAuthorization();

app.MapPost("/delete-message", async (DeleteMsgReq req, ClaimsPrincipal user, AppDbContext db) =>
{
    var me = GetRequiredUserId(user);
    var msg = await db.Messages.FirstOrDefaultAsync(m => m.Id == req.MessageId);
    if (msg is null) return Results.NotFound(new ApiError("Повідомлення не знайдено."));
    if (msg.SenderId != me && msg.ReceiverId != me) return Results.Forbid();
    if (msg.SenderId == me) { msg.DeletedForSender = true; if (req.ForEveryone) msg.DeletedForReceiver = true; } else { msg.DeletedForReceiver = true; }
    if (msg.DeletedForSender && msg.DeletedForReceiver) db.Messages.Remove(msg);
    await db.SaveChangesAsync();
    return Results.Ok(new ApiMessage("Повідомлення видалено."));
}).RequireAuthorization();

app.MapPost("/delete-chat", async (DeleteChatReq req, ClaimsPrincipal user, AppDbContext db) =>
{
    var me = GetRequiredUserId(user);
    var messages = await db.Messages.Where(m => 
        (m.SenderId == me && m.ReceiverId == req.TargetUserId) || 
        (m.SenderId == req.TargetUserId && m.ReceiverId == me)).ToListAsync();

    foreach (var msg in messages)
    {
        if (msg.SenderId == me) {
            msg.DeletedForSender = true;
            if (req.ForEveryone) msg.DeletedForReceiver = true;
        } else {
            msg.DeletedForReceiver = true; 
        }
    }
    
    db.Messages.RemoveRange(messages.Where(m => m.DeletedForSender && m.DeletedForReceiver));
    await db.SaveChangesAsync();
    
    return Results.Ok(new ApiMessage("Чат видалено."));
}).RequireAuthorization();

app.MapUpdateEndpoints(); 
app.Run();

static int GetRequiredUserId(ClaimsPrincipal user) => int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
static string CreateToken(User user, string jwtKey, string issuer, string audience)
{
    var claims = new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()), new Claim(ClaimTypes.Name, user.Username ?? $"user{user.Id}"), new Claim(ClaimTypes.MobilePhone, user.PhoneNumber) };
    var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
    var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
    return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(issuer, audience, claims, expires: DateTime.UtcNow.AddDays(30), signingCredentials: creds));
}