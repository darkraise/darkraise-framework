using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

public class Customer { public int Id { get; set; } public List<Order> Orders { get; set; } = []; public Passport? Passport { get; set; } }
public class Order { public int Id { get; set; } public int CustomerId { get; set; } public Customer? Customer { get; set; } public List<Line> Lines { get; set; } = []; }
public class Line { public int Id { get; set; } public int OrderId { get; set; } public Order? Order { get; set; } }
public class Passport { public int Id { get; set; } public int CustomerId { get; set; } public Customer? Customer { get; set; } }
public class Crate { public int Id { get; set; } public List<Box> Boxes { get; set; } = []; }
public class Box { public int Id { get; set; } public int? CrateId { get; set; } public Crate? Crate { get; set; } }

public class Ctx(SqliteConnection c) : DbContext
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<Line> Lines => Set<Line>();
    public DbSet<Passport> Passports => Set<Passport>();
    public DbSet<Crate> Crates => Set<Crate>();
    public DbSet<Box> Boxes => Set<Box>();
    protected override void OnConfiguring(DbContextOptionsBuilder o) => o.UseSqlite(c);
    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<Order>().Property(x => x.Id).ValueGeneratedNever();
        m.Entity<Customer>().Property(x => x.Id).ValueGeneratedNever();
        m.Entity<Line>().Property(x => x.Id).ValueGeneratedNever();
        m.Entity<Passport>().Property(x => x.Id).ValueGeneratedNever();
        m.Entity<Crate>().Property(x => x.Id).ValueGeneratedNever();
        m.Entity<Box>().Property(x => x.Id).ValueGeneratedNever();
        m.Entity<Customer>().HasOne(x => x.Passport).WithOne(x => x.Customer).HasForeignKey<Passport>(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
        m.Entity<Box>().HasOne(x => x.Crate).WithMany(x => x.Boxes).HasForeignKey(x => x.CrateId).IsRequired().OnDelete(DeleteBehavior.Cascade);
    }
}

static class P
{
    static string S(EntityEntry e) => e.State.ToString()[0..1];
    public static string Dump(Ctx x)
    {
        var parts = new List<string>();
        foreach (var e in x.ChangeTracker.Entries().OrderBy(e => e.Metadata.ClrType.Name).ThenBy(e => e.Property("Id").CurrentValue))
        {
            if (e.State == EntityState.Unchanged) continue;
            string fk = e.Entity switch { Order o => $" c{o.CustomerId}", Line l => $" o{l.OrderId}", Passport p => $" c{p.CustomerId}", Box b => $" k{b.CrateId?.ToString() ?? "null"}", _ => "" };
            parts.Add($"{e.Metadata.ClrType.Name}{e.Property("Id").CurrentValue}:{S(e)}{fk}");
        }
        return parts.Count == 0 ? "(all Unchanged)" : string.Join(" ", parts);
    }
    public static string Rows(SqliteConnection c)
    {
        using var x = new Ctx(c);
        var o = string.Join(",", x.Orders.AsNoTracking().OrderBy(o => o.Id).Select(o => $"{o.Id}:c{o.CustomerId}"));
        var l = string.Join(",", x.Lines.AsNoTracking().OrderBy(o => o.Id).Select(o => $"{o.Id}:o{o.OrderId}"));
        var p = string.Join(",", x.Passports.AsNoTracking().OrderBy(o => o.Id).Select(o => $"{o.Id}:c{o.CustomerId}"));
        var b = string.Join(",", x.Boxes.AsNoTracking().OrderBy(o => o.Id).Select(o => $"{o.Id}:k{o.CrateId}"));
        return $"orders[{o}] lines[{l}] passports[{p}] boxes[{b}]";
    }
}

class Program
{
    static void Main()
    {
        var scenarios = new (string Name, Action<Ctx, Func<string, string>> Run)[]
        {
            ("S1 order removed from its collection, detected, put back", (x, log) => {
                var c1 = x.Customers.Find(1)!; var o = x.Orders.Find(10)!;
                c1.Orders.Remove(o); x.ChangeTracker.DetectChanges(); log("after remove+detect");
                c1.Orders.Add(o); x.ChangeTracker.DetectChanges(); log("after put back+detect"); }),
            ("S2 order removed, detected, added to the other customer", (x, log) => {
                var o = x.Orders.Find(10)!;
                x.Customers.Find(1)!.Orders.Remove(o); x.ChangeTracker.DetectChanges(); log("after remove+detect");
                x.Customers.Find(2)!.Orders.Add(o); x.ChangeTracker.DetectChanges(); log("after add to 2+detect"); }),
            ("S3 order.Customer = null, detected, set back", (x, log) => {
                var o = x.Orders.Find(10)!;
                o.Customer = null; x.ChangeTracker.DetectChanges(); log("after null+detect");
                o.Customer = x.Customers.Find(1); x.ChangeTracker.DetectChanges(); log("after set back+detect"); }),
            ("S4 one-to-one: a.Passport = new, detected, set 11 back", (x, log) => {
                var a = x.Customers.Find(1)!; var p11 = a.Passport!;
                a.Passport = new Passport { Id = 13 }; x.ChangeTracker.DetectChanges(); log("after new+detect");
                a.Passport = p11; x.ChangeTracker.DetectChanges(); log("after set back+detect"); }),
            ("S5 one-to-one: a.Passport = p12 (b's), detected, set 11 back", (x, log) => {
                var a = x.Customers.Find(1)!; var b = x.Customers.Find(2)!; var p11 = a.Passport!;
                a.Passport = b.Passport; x.ChangeTracker.DetectChanges(); log("after move+detect");
                a.Passport = p11; x.ChangeTracker.DetectChanges(); log("after set back+detect"); }),
            ("S6 nullable key of a required relationship set null, detected, set back", (x, log) => {
                var bx = x.Boxes.Find(5)!;
                bx.CrateId = null; x.ChangeTracker.DetectChanges(); log("after null+detect");
                bx.CrateId = 1; x.ChangeTracker.DetectChanges(); log("after set back+detect"); }),
            ("S7 orphan with children, saved as orphan", (x, log) => {
                var o = x.Orders.Find(10)!; _ = x.Lines.ToList();
                x.Customers.Find(1)!.Orders.Remove(o); x.ChangeTracker.DetectChanges(); log("after remove+detect"); }),
            ("S8 orphan, then Remove(order), then put back", (x, log) => {
                var c1 = x.Customers.Find(1)!; var o = x.Orders.Find(10)!;
                c1.Orders.Remove(o); x.ChangeTracker.DetectChanges();
                x.Orders.Remove(o); log("after explicit Remove");
                c1.Orders.Add(o); x.ChangeTracker.DetectChanges(); log("after put back+detect"); }),
            ("S9 new order added, detected, removed, detected, put back", (x, log) => {
                var c1 = x.Customers.Find(1)!; var n = new Order { Id = 30 };
                c1.Orders.Add(n); x.ChangeTracker.DetectChanges(); log("after add+detect");
                c1.Orders.Remove(n); x.ChangeTracker.DetectChanges(); log("after remove+detect");
                c1.Orders.Add(n); x.ChangeTracker.DetectChanges(); log("after put back+detect"); }),
            ("S10 new order added, detected, removed: saved", (x, log) => {
                var c1 = x.Customers.Find(1)!; var n = new Order { Id = 30 };
                c1.Orders.Add(n); x.ChangeTracker.DetectChanges();
                c1.Orders.Remove(n); x.ChangeTracker.DetectChanges(); log("after remove+detect"); }),
            ("S11 orphan, State = Unchanged", (x, log) => {
                var o = x.Orders.Find(10)!;
                x.Customers.Find(1)!.Orders.Remove(o); x.ChangeTracker.DetectChanges();
                x.Entry(o).State = EntityState.Unchanged; log("after State=Unchanged"); }),
            ("S12 orphan, a failing save, then put back and saved again", (x, log) => {
                var c1 = x.Customers.Find(1)!; var o = x.Orders.Find(10)!;
                c1.Orders.Remove(o); x.ChangeTracker.DetectChanges();
                x.Database.ExecuteSqlRaw("CREATE TRIGGER t BEFORE DELETE ON Orders BEGIN SELECT RAISE(ABORT, 'no'); END;");
                try { x.SaveChanges(); log("first save passed?"); } catch (DbUpdateException e) { log("first save failed: " + e.InnerException?.Message); }
                x.Database.ExecuteSqlRaw("DROP TRIGGER t;");
                c1.Orders.Add(o); x.ChangeTracker.DetectChanges(); log("after put back+detect"); }),
            ("S13 orphan read through Entry(order).Property(CustomerId)", (x, log) => {
                var o = x.Orders.Find(10)!;
                x.Customers.Find(1)!.Orders.Remove(o); x.ChangeTracker.DetectChanges();
                var p = x.Entry(o).Property(e => e.CustomerId);
                log($"state {x.Entry(o).State}, CustomerId {p.CurrentValue}, IsModified {p.IsModified}, o.Customer {(o.Customer is null ? "null" : "set")}"); }),
            ("S14 orphan, its principal deleted, then save", (x, log) => {
                var c1 = x.Customers.Find(1)!; var o = x.Orders.Find(10)!; _ = x.Lines.ToList();
                c1.Orders.Remove(o); x.ChangeTracker.DetectChanges();
                x.Customers.Remove(c1); log("after principal Remove"); }),
            ("S15 orphan, query reads the same row again", (x, log) => {
                var o = x.Orders.Find(10)!;
                x.Customers.Find(1)!.Orders.Remove(o); x.ChangeTracker.DetectChanges();
                var again = x.Orders.Where(e => e.CustomerId == 1).ToList(); log($"query got {again.Count} order(s), same instance {again.Contains(o)}"); }),
        };
        foreach (var timing in new[] { CascadeTiming.Immediate, CascadeTiming.OnSaveChanges })
        {
            Console.WriteLine($"===== DeleteOrphansTiming = {timing}");
            foreach (var (name, run) in scenarios)
            {
                using var c = new SqliteConnection("Data Source=:memory:"); c.Open();
                using (var s = new Ctx(c))
                {
                    s.Database.EnsureCreated();
                    s.Customers.AddRange(new Customer { Id = 1, Passport = new Passport { Id = 11 } }, new Customer { Id = 2, Passport = new Passport { Id = 12 } });
                    s.Orders.AddRange(new Order { Id = 10, CustomerId = 1, Lines = [new Line { Id = 100 }, new Line { Id = 101 }] }, new Order { Id = 20, CustomerId = 2 });
                    s.Crates.AddRange(new Crate { Id = 1 }, new Crate { Id = 2 });
                    s.Boxes.Add(new Box { Id = 5, CrateId = 1 });
                    s.SaveChanges();
                }
                Console.WriteLine($"-- {name}");
                using var x = new Ctx(c);
                x.ChangeTracker.DeleteOrphansTiming = timing;
                _ = x.Customers.Include(e => e.Orders).Include(e => e.Passport).ToList();
                _ = x.Crates.Include(e => e.Boxes).ToList();
                try
                {
                    run(x, label => { Console.WriteLine($"   {label}: {P.Dump(x)}"); return label; });
                    Console.WriteLine($"   before save: {P.Dump(x)}");
                    x.SaveChanges();
                    Console.WriteLine($"   saved; after: {P.Dump(x)}");
                }
                catch (Exception e) { Console.WriteLine($"   THREW {e.GetType().Name}: {e.Message.Split('\n')[0]}"); }
                Console.WriteLine($"   rows: {P.Rows(c)}");
            }
        }
    }
}
