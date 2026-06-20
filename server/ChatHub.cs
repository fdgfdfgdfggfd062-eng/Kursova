using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

[Authorize]
public class ChatHub : Hub
{
    private readonly IServiceProvider _services;

    public ChatHub(IServiceProvider services)
    {
        _services = services;
    }

    public override async Task OnConnectedAsync()
    {
        var userId = GetUserId();
        if (userId <= 0)
        {
            Context.Abort();
            return;
        }
        await Groups.AddToGroupAsync(Context.ConnectionId, GetUserGroup(userId));
        await SetUserOnlineStatus(userId, true);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var userId = GetUserId();
        if (userId > 0)
        {
            await SetUserOnlineStatus(userId, false);
        }
        await base.OnDisconnectedAsync(exception);
    }

    public async Task UpdatePresence(bool isOnline)
    {
        var userId = GetUserId();
        if (userId > 0)
        {
            await SetUserOnlineStatus(userId, isOnline);
        }
    }

    public async Task MarkAsRead(int senderId)
    {
        var myId = GetUserId();
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        
        var unreadMsgs = await db.Messages
            .Where(m => m.SenderId == senderId && m.ReceiverId == myId && !m.IsRead)
            .ToListAsync();
            
        if (unreadMsgs.Any())
        {
            foreach(var m in unreadMsgs) m.IsRead = true;
            await db.SaveChangesAsync();
            await Clients.Group(GetUserGroup(senderId)).SendAsync("MessagesMarkedAsRead", myId);
        }
    }

    private async Task SetUserOnlineStatus(int userId, bool isOnline)
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.FindAsync(userId);
        if (user != null)
        {
            user.IsOnline = isOnline;
            if (!isOnline) user.LastSeenUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await Clients.All.SendAsync("UserStatusChanged", userId, isOnline, user.LastSeenUtc.ToString("o"));
        }
    }

public async Task SendMessage(int toUserId, string text)
{
    var senderId = GetUserId();
    if (senderId <= 0) return;

    using var scope = _services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    
    var me = await db.Users.FindAsync(senderId);
    var receiver = await db.Users.FindAsync(toUserId);

    // --- ЛОГИКА МАССОВОЙ РАССЫЛКИ ---
    // Если пишет Developer И получатель — это аккаунт @Update
    if (me?.PhoneNumber == "+380966666666" && receiver?.PhoneNumber == "+380955555555")
    {
        var allUsers = await db.Users.Where(u => u.PhoneNumber != "+380966666666" && u.PhoneNumber != "+380955555555").ToListAsync();
        var now = DateTime.UtcNow;

        foreach (var user in allUsers)
        {
            db.Messages.Add(new Message {
                SenderId = senderId, // Отправлено от Developer
                ReceiverId = user.Id,
                Text = text,
                CreatedAtUtc = now,
                IsRead = false
            });
        }
        await db.SaveChangesAsync();

        // Трансляция всем онлайн-юзерам (кроме тех аккаунтов)
        await Clients.All.SendAsync("ReceiveMessage", 0, senderId, 0, text, now.ToString("o"), false);
        return;
    }

    // --- ОБЫЧНАЯ ЛОГИКА (БЕЗ ИЗМЕНЕНИЙ) ---
    text = (text ?? string.Empty).Trim();
    if (string.IsNullOrWhiteSpace(text) || text.Length > 4000) return;
    if (receiver == null) return;

    var blockedByTarget = await db.Blocks.AnyAsync(b => b.BlockerId == toUserId && b.BlockedId == senderId);
    if (blockedByTarget) return;

    var msg = new Message { SenderId = senderId, ReceiverId = toUserId, Text = text, CreatedAtUtc = DateTime.UtcNow, IsRead = false };
    db.Messages.Add(msg);
    await db.SaveChangesAsync();

    var timeStr = msg.CreatedAtUtc.ToString("o");
    await Clients.Group($"user:{senderId}").SendAsync("ReceiveMessage", msg.Id, senderId, toUserId, text, timeStr, false);
    if (senderId != toUserId)
    {
        await Clients.Group($"user:{toUserId}").SendAsync("ReceiveMessage", msg.Id, senderId, toUserId, text, timeStr, false);
    }
}

    private int GetUserId()
    {
        var value = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(value, out var id) ? id : 0;
    }

    private static string GetUserGroup(int userId) => $"user:{userId}";
}