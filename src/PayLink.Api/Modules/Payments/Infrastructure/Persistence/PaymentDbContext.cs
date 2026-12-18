using Microsoft.EntityFrameworkCore;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.Payments.Infrastructure.Persistence;

public class PaymentDbContext(DbContextOptions<PaymentDbContext> options) : DbContext(options)
{
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<AccountBlock> AccountBlocks => Set<AccountBlock>();
    public DbSet<PaymentAuditLog> AuditLog => Set<PaymentAuditLog>();
    public DbSet<RefundRequest> RefundRequests => Set<RefundRequest>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.ApplyConfigurationsFromAssembly(typeof(PaymentConfiguration).Assembly);
}