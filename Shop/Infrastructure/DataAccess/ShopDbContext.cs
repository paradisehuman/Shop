using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Events;
using Shop.Domain.ValueObjects;
using Shop.Infrastructure.Email;
using Shop.Infrastructure.Identity;
using Shop.Infrastructure.Inbox;
using Shop.Infrastructure.Outbox;

namespace Shop.Infrastructure.DataAccess;

public class ShopDbContext : IdentityUserContext<Account, Guid>, IDataProtectionKeyContext
{
    public DbSet<Product> Products { get; set; }
    public DbSet<Basket> Baskets { get; set; }
    public DbSet<Customer> Customers { get; set; }
    public DbSet<Discount> Discounts { get; set; }
    public DbSet<Order> Orders { get; set; }
    public DbSet<OrderReturn> OrderReturns { get; set; }
    public DbSet<Payment> Payments { get; set; }
    public DbSet<StockReminder> StockReminders { get; set; }
    public DbSet<OutboxMessage> OutboxMessages { get; set; }
    public DbSet<InboxMessage> InboxMessages { get; set; }
    public DbSet<EmailMessage> Emails { get; set; }
    /// <summary>These protect the sign-in cookies. In the database, they survive a new API container.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; }

    public ShopDbContext(DbContextOptions<ShopDbContext> options)
        : base(options)
    {
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        MoveEventsToOutbox();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        MoveEventsToOutbox();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>Events are saved in the same transaction as the changes that raised them.</summary>
    private void MoveEventsToOutbox()
    {
        var sources = ChangeTracker.Entries<IHasDomainEvents>().Select(e => e.Entity).ToList();
        var events = sources.SelectMany(s => s.DomainEvents).OrderBy(e => e.OccurredOn).ToList();

        OutboxMessages.AddRange(events.Select(e => new OutboxMessage(e)));
        sources.ForEach(s => s.ClearDomainEvents());
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder); // the account tables

        modelBuilder.Entity<Account>()
            .HasOne(a => a.Customer)
            .WithOne()
            .HasForeignKey<Account>(a => a.CustomerId);

        // Only AccountEmails changes these, with its own statement. Identity saves the whole account, for example after a
        // wrong password, and must not write back the times it read before.
        foreach (var time in new[] { nameof(Account.ConfirmationWrittenAt), nameof(Account.PasswordResetWrittenAt) })
        {
            modelBuilder.Entity<Account>().Property(time).Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);
        }

        modelBuilder.Entity<OutboxMessage>().Property(m => m.Type).HasMaxLength(200);

        modelBuilder.Entity<InboxMessage>().HasKey(m => new { m.EventId, m.Consumer });
        modelBuilder.Entity<InboxMessage>().Property(m => m.Consumer).HasMaxLength(200);
        modelBuilder.Entity<InboxMessage>().HasIndex(m => m.HandledOn); // for the cleanup

        modelBuilder.Entity<EmailMessage>().Property(m => m.To).HasMaxLength(256);
        modelBuilder.Entity<EmailMessage>().Property(m => m.Subject).HasMaxLength(200);
        modelBuilder.Entity<EmailMessage>().HasIndex(m => m.NextTryOn);
        
        modelBuilder.Ignore<DomainEvent>();

        // SQL Server changes this value on every update. A save fails if another request changed the row first.
        foreach (var type in new[] { typeof(Product), typeof(Basket), typeof(Discount), typeof(Order), typeof(Payment) })
        {
            modelBuilder.Entity(type).Property<byte[]>("RowVersion").IsRowVersion();
        }
        
        modelBuilder.Entity<Product>()
            .OwnsOne(p => p.Stock, p => { p.Property(x => x.Quantity).HasColumnName("Stock").IsRequired(); });
        
        modelBuilder.Entity<Product>()
            .OwnsOne(p => p.Price, p => { p.Property(x => x.Value).HasColumnName("Price").IsRequired(); });
        
        modelBuilder.Entity<BasketItem>()
            .HasKey(b => b.Id);

        // Required, so an item that is removed from its basket is deleted.
        modelBuilder.Entity<Basket>()
            .HasMany(b => b.Items)
            .WithOne()
            .HasForeignKey("BasketId")
            .IsRequired();
        
        modelBuilder.Entity<BasketItem>()
            .OwnsOne(p => p.Price, p => { p.Property(x => x.Value).HasColumnName("Price").IsRequired(); });

        modelBuilder.Entity<Basket>()
            .HasOne(b => b.Discount)
            .WithOne()
            .HasForeignKey<Basket>(b => b.DiscountId);

        modelBuilder.Entity<Order>()
            .OwnsOne(o => o.TotalPrice, p => { p.Property(x => x.Value).HasColumnName("TotalPrice").IsRequired(); });

        modelBuilder.Entity<Order>().OwnsOne(o => o.Address, ConfigureAddress);

        // One payment can never have two orders.
        modelBuilder.Entity<Order>().HasOne(o => o.Payment).WithOne().HasForeignKey<Order>("PaymentId");

        // For the admin's list. It holds only the few orders that still have to be sent.
        modelBuilder.Entity<Order>().HasIndex(o => o.CreatedAt).HasFilter("[ShippedAt] IS NULL AND [CancelledAt] IS NULL");

        modelBuilder.Entity<Order>()
            .HasMany(o => o.Items)
            .WithOne()
            .HasForeignKey("OrderId")
            .IsRequired();

        modelBuilder.Entity<OrderItem>()
            .OwnsOne(i => i.UnitPrice, p => { p.Property(x => x.Value).HasColumnName("UnitPrice").IsRequired(); });

        modelBuilder.Entity<Order>().HasMany(o => o.Returns).WithOne().HasForeignKey(r => r.OrderId).IsRequired();

        // The constructor sets the ID. Without this, EF Core would take a new return of a loaded order for an existing row.
        modelBuilder.Entity<OrderReturn>().Property(r => r.Id).ValueGeneratedNever();
        modelBuilder.Entity<OrderReturn>().Property(r => r.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        modelBuilder.Entity<OrderReturn>().HasIndex(r => r.Status); // for the background job and the admin's list
        modelBuilder.Entity<OrderReturn>()
            .OwnsOne(r => r.Amount, p => { p.Property(x => x.Value).HasColumnName("Amount").IsRequired(); });
        modelBuilder.Entity<OrderReturn>().HasMany(r => r.Items).WithOne().HasForeignKey("ReturnId").IsRequired();
        modelBuilder.Entity<ReturnItem>()
            .OwnsOne(i => i.UnitPrice, p => { p.Property(x => x.Value).HasColumnName("UnitPrice").IsRequired(); });
        modelBuilder.Entity<ReturnItem>().Navigation(i => i.UnitPrice).IsRequired();

        modelBuilder.Entity<Payment>()
            .OwnsOne(p => p.Amount, p => { p.Property(x => x.Value).HasColumnName("Amount").IsRequired(); });
        modelBuilder.Entity<Payment>().Navigation(p => p.Amount).IsRequired();
        modelBuilder.Entity<Payment>().OwnsOne(p => p.Address, ConfigureAddress);
        modelBuilder.Entity<Payment>().Property(p => p.Status).HasConversion<string>().HasMaxLength(20).IsRequired();

        // A customer has at most one open payment, also when several requests start one at the same moment.
        modelBuilder.Entity<Payment>().HasIndex(p => p.CustomerId).IsUnique().HasFilter("[Status] = 'Open'");
        modelBuilder.Entity<Payment>().HasIndex(p => p.Status); // for the background jobs

        modelBuilder.Entity<Discount>()
            .Property(d => d.Title)
            .HasMaxLength(100)
            .IsRequired();
        
        modelBuilder.Entity<Discount>()
            .HasOne(d => d.Customer)
            .WithMany() 
            .HasForeignKey(d => d.CustomerId)
            .IsRequired();
        
        modelBuilder.Entity<Discount>()
            .Property(d => d.Status)
            .HasConversion<string>()
            .IsRequired();
        
        modelBuilder.Entity<StockReminder>().HasKey(r => new { r.ProductId, r.CustomerId });
        modelBuilder.Entity<StockReminder>().HasOne<Product>().WithMany().HasForeignKey(r => r.ProductId);
        modelBuilder.Entity<StockReminder>().HasOne<Customer>().WithMany().HasForeignKey(r => r.CustomerId);

        modelBuilder.Entity<Customer>()
            .Property(c => c.FirstName)
            .HasMaxLength(100)
            .IsRequired();
        
        modelBuilder.Entity<Basket>()
            .Property(b => b.Status)
            .HasConversion<string>()
            .IsRequired();
    }

    private static void ConfigureAddress<T>(OwnedNavigationBuilder<T, Address> address) where T : class
    {
        address.Property(x => x.Name).HasMaxLength(Address.MaxLength).IsRequired();
        address.Property(x => x.Street).HasMaxLength(Address.MaxLength).IsRequired();
        address.Property(x => x.PostalCode).HasMaxLength(Address.MaxLength).IsRequired();
        address.Property(x => x.City).HasMaxLength(Address.MaxLength).IsRequired();
        address.Property(x => x.Country).HasMaxLength(Address.MaxLength).IsRequired();
    }
}
