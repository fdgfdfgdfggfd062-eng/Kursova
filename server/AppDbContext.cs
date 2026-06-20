using System;
using Microsoft.EntityFrameworkCore;

public class User
{
    public int Id { get; set; }
    public string PhoneNumber { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string PasswordSalt { get; set; } = "";
    public string? Username { get; set; }
    public string? AvatarUrl { get; set; }
    public bool IsOnline { get; set; }
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
    public bool HidePhoneNumber { get; set; }
}

public class Message
{
    public int Id { get; set; }
    public int SenderId { get; set; }
    public int ReceiverId { get; set; }
    public string Text { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public bool DeletedForSender { get; set; }
    public bool DeletedForReceiver { get; set; }
    
    // ДОБАВИЛИ ПОЛЕ В БАЗУ ДАННЫХ:
    public bool IsRead { get; set; } 
}

public class PhoneVerification
{
    public int Id { get; set; }
    public string PhoneNumber { get; set; } = "";
    public string CodeHash { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public int AttemptsLeft { get; set; }
    public bool IsUsed { get; set; }
}

public class Block
{
    public int Id { get; set; }
    public int BlockerId { get; set; }
    public int BlockedId { get; set; }
}

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) {}

    public DbSet<User> Users => Set<User>();
    public DbSet<PhoneVerification> PhoneVerifications => Set<PhoneVerification>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<Block> Blocks => Set<Block>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(entity =>
        {
            entity.HasIndex(x => x.PhoneNumber).IsUnique();
            entity.HasIndex(x => x.Username).IsUnique();
            entity.Property(x => x.PhoneNumber).HasMaxLength(20);
            entity.Property(x => x.PasswordHash).HasMaxLength(256);
            entity.Property(x => x.PasswordSalt).HasMaxLength(256);
            entity.Property(x => x.Username).HasMaxLength(64);
        });

        modelBuilder.Entity<PhoneVerification>(entity =>
        {
            entity.HasIndex(x => new { x.PhoneNumber, x.IsUsed });
            entity.Property(x => x.PhoneNumber).HasMaxLength(20);
            entity.Property(x => x.CodeHash).HasMaxLength(256);
        });

        modelBuilder.Entity<Message>(entity =>
        {
            entity.HasIndex(x => new { x.SenderId, x.ReceiverId, x.CreatedAtUtc });
            entity.Property(x => x.Text).HasMaxLength(4000);
        });

        modelBuilder.Entity<Block>(entity =>
        {
            entity.HasIndex(x => new { x.BlockerId, x.BlockedId }).IsUnique();
        });

        base.OnModelCreating(modelBuilder);
    }
}