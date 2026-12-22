using Microsoft.EntityFrameworkCore;
using PortalMicroService.Models.v1;

namespace PortalMicroService.Data
{
    public class PortalDbContext(DbContextOptions<PortalDbContext> options) : DbContext(options)
    {
        public DbSet<MedilinkTransaction> MedilinkTransactions => Set<MedilinkTransaction>();
        public DbSet<PortalTransactionLog> TransactionLogs => Set<PortalTransactionLog>();
    }
}