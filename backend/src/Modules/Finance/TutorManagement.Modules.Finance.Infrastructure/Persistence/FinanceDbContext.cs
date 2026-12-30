using Microsoft.EntityFrameworkCore;
using TutorManagement.Modules.Finance.Domain.Payments;
using TutorManagement.Modules.Finance.Domain.Payroll;
using TutorManagement.Modules.Finance.Domain.Tuition;

namespace TutorManagement.Modules.Finance.Infrastructure.Persistence;

public sealed class FinanceDbContext(DbContextOptions<FinanceDbContext> options) : DbContext(options)
{
    public const string Schema = "finance";

    public DbSet<ClassFee> ClassFees => Set<ClassFee>();
    public DbSet<ClassBillingAnchor> ClassBillingAnchors => Set<ClassBillingAnchor>();
    public DbSet<TuitionCharge> TuitionCharges => Set<TuitionCharge>();
    public DbSet<TuitionDiscount> TuitionDiscounts => Set<TuitionDiscount>();
    public DbSet<Receipt> Receipts => Set<Receipt>();
    public DbSet<ReceiptAllocation> ReceiptAllocations => Set<ReceiptAllocation>();
    public DbSet<StudentBalance> StudentBalances => Set<StudentBalance>();
    public DbSet<BalanceEntry> BalanceEntries => Set<BalanceEntry>();
    public DbSet<RefundRequest> RefundRequests => Set<RefundRequest>();
    public DbSet<FinanceSettings> FinanceSettings => Set<FinanceSettings>();
    public DbSet<PaymentIntent> PaymentIntents => Set<PaymentIntent>();
    public DbSet<PaymentProviderConfig> PaymentProviderConfigs => Set<PaymentProviderConfig>();
    public DbSet<PaymentWebhookDelivery> PaymentWebhookDeliveries => Set<PaymentWebhookDelivery>();
    public DbSet<BankTransaction> BankTransactions => Set<BankTransaction>();
    public DbSet<PaymentAuditEvent> PaymentAuditEvents => Set<PaymentAuditEvent>();
    public DbSet<ReconciliationRun> ReconciliationRuns => Set<ReconciliationRun>();
    public DbSet<ReconciliationFinding> ReconciliationFindings => Set<ReconciliationFinding>();
    public DbSet<PaymentAlert> PaymentAlerts => Set<PaymentAlert>();
    public DbSet<PayrollConfig> PayrollConfigs => Set<PayrollConfig>();
    public DbSet<PayrollConfigChange> PayrollConfigChanges => Set<PayrollConfigChange>();
    public DbSet<PayRate> PayRates => Set<PayRate>();
    public DbSet<PayrollAdjustment> PayrollAdjustments => Set<PayrollAdjustment>();
    public DbSet<SharedExpense> SharedExpenses => Set<SharedExpense>();
    public DbSet<PayrollPayout> PayrollPayouts => Set<PayrollPayout>();
    public DbSet<PayrollDispute> PayrollDisputes => Set<PayrollDispute>();
    public DbSet<PayrollClosedMonth> PayrollMonths => Set<PayrollClosedMonth>();
    public DbSet<PayrollCarry> PayrollCarries => Set<PayrollCarry>();
    public DbSet<PayrollMonthEvent> PayrollMonthEvents => Set<PayrollMonthEvent>();

    /// <summary>
    /// Every save also writes the balance lines of the money its receipts and refunds moved (docs/SO-DU-HOC-SINH-KE-HOACH.md), so
    /// receipt, allocation, line and balance commit together or not at all, whichever code path asked for the save.
    /// </summary>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        foreach (var center in TakeMovements())
        {
            var students = center.Select(x => x.StudentId).Distinct().ToArray();
            var balances = await BalancesOf(center.Key, students).ToListAsync(cancellationToken);
            Write(center.Key, center, balances);
        }
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        foreach (var center in TakeMovements())
            Write(center.Key, center, [.. BalancesOf(center.Key, center.Select(x => x.StudentId).Distinct().ToArray())]);
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    private IGrouping<Guid, BalanceMovement>[] TakeMovements() => ChangeTracker.Entries<IBalanceSource>().ToArray()
        .SelectMany(x => x.Entity.TakeMovements().Select(m => (x.Entity.CenterId, Movement: m)))
        .OrderBy(x => x.Movement.Order).GroupBy(x => x.CenterId, x => x.Movement).ToArray();

    private IQueryable<StudentBalance> BalancesOf(Guid centerId, Guid[] students) =>
        StudentBalances.AsTracking().Where(x => x.CenterId == centerId && students.Contains(x.StudentId));

    private void Write(Guid centerId, IEnumerable<BalanceMovement> movements, List<StudentBalance> balances)
    {
        var byStudent = balances.ToDictionary(x => x.StudentId);
        foreach (var movement in movements)
        {
            if (!byStudent.TryGetValue(movement.StudentId, out var balance))
            {
                byStudent[movement.StudentId] = balance = new StudentBalance(centerId, movement.StudentId);
                StudentBalances.Add(balance);
            }
            BalanceEntries.Add(balance.Apply(movement));
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FinanceDbContext).Assembly);
    }
}
