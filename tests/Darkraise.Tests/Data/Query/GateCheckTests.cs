using System.Collections;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;
using Darkraise.Data;
using Darkraise.Data.Metadata;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;
using Darkraise.Tests.Data.Saving.Fakes;
using Xunit;
using Bank = Darkraise.Data.Testing.Model.Concurrency;
using Led = Darkraise.Data.Testing.Model.Grouping;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Query;

/// <summary>A golden case whose query translates to SQL text: the tree it builds over a context and its terminal.</summary>
internal sealed record GoldenQuery(Func<QueryShop, Expression> Tree, TerminalOperator Terminal);

// Data gates register row 9 (spec §3.11, A5): over every golden case that produces text, each value of the query is
// replaced by a sentinel no SQL could contain; the text must hold no sentinel, no literal but §3.10's, and no
// identifier but the model's tables and columns and the module's aliases.
public sealed partial class GateCheckTests
{
    private const string Offline = "Host=localhost;Username=none;Database=none";

    private static readonly Dictionary<string, GateCase> Cases = new(
        OperatorGoldenTests
            .GateQueries.Concat(ExpressionGoldenTests.GateQueries)
            .Concat(StringCollectionGoldenTests.GateQueries)
            .Concat(NullSemanticsGoldenTests.GateQueries)
            .Concat(ProjectionGoldenTests.GateQueries)
            .Concat(RawQueries)
            .Select(c => new KeyValuePair<string, GateCase>(
                c.Key,
                new GateCase(QueryShop.Offline, context => c.Value.Tree((QueryShop)context), c.Value.Terminal)
            ))
            .Concat(RelationshipQueries)
            .Concat(LedgerQueries)
            .Concat(BulkQueries)
    );

    // Every statement form of grouping, set operations, subqueries, captured queries, entity equality, date members, paged
    // inners, projected collections and per-group elements: one case per translating golden test of this epic, each with
    // values of the application where the form takes them.
    private static IEnumerable<KeyValuePair<string, GateCase>> LedgerQueries
    {
        get
        {
            int year = 2025;
            int n = 2;
            int s = 1;
            decimal t = 20m;
            string name = "Ann";
            DateTime day = new(2025, 3, 2, 0, 0, 0, DateTimeKind.Utc);
            DateTime since = new(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
            var customer = new Led.Customer { Id = 7, Name = "Ada" };
            var order = new Led.Order { Id = 9 };
            Led.OrderStatus status = Led.OrderStatus.Paid;
            Led.Order? none = null;
            Led.Customer? nobody = null;

            static Led.LedgerContext L(DbContext c) => (Led.LedgerContext)c;

            (string Name, Func<DbContext, IQueryable> Query, TerminalOperator Terminal)[] cases =
            [
                (
                    "Dates/members",
                    c =>
                        L(c)
                            .Orders.Where(o =>
                                o.PlacedOn.Year == year
                                && o.LocalStamp.Month > n
                                && o.Stamped.Day != n
                                && o.Day.DayOfYear > n
                                && o.At.Hour < year
                            )
                            .Select(o => new
                            {
                                o.PlacedOn.DayOfWeek,
                                o.PlacedOn.Minute,
                                o.PlacedOn.Second,
                                AtSecond = o.At.Second,
                            }),
                    TerminalOperator.ToList
                ),
                ("Dates/date", c => L(c).Orders.Where(o => o.PlacedOn.Date == day).Select(o => o.Id), TerminalOperator.ToList),
                (
                    "Grouping/aggregates",
                    c =>
                        L(c)
                            .Orders.GroupBy(o => o.CustomerId)
                            .Select(g => new
                            {
                                g.Key,
                                N = g.Count(),
                                Total = g.Sum(o => o.Total),
                                Mean = g.Average(o => o.Total),
                                Large = g.Count(o => o.Total > t),
                                Notes = g.Select(o => o.Note).Distinct().Count(),
                            }),
                    TerminalOperator.ToList
                ),
                (
                    "Grouping/keys",
                    c =>
                        L(c)
                            .Orders.GroupBy(o => new
                            {
                                o.CustomerId,
                                o.PlacedOn.Year,
                                Large = o.Total > t,
                            })
                            .Select(g => new
                            {
                                g.Key.CustomerId,
                                g.Key.Year,
                                N = g.LongCount(),
                            }),
                    TerminalOperator.ToList
                ),
                (
                    "Grouping/having",
                    c => L(c).Orders.GroupBy(o => o.CustomerId).Where(g => g.Sum(o => o.Total) > t).Select(g => g.Key),
                    TerminalOperator.ToList
                ),
                (
                    "Grouping/paged-source",
                    c =>
                        L(c)
                            .Orders.OrderBy(o => o.Id)
                            .Skip(s)
                            .GroupBy(o => o.CustomerId)
                            .Select(g => new { g.Key, N = g.Count() }),
                    TerminalOperator.ToList
                ),
                (
                    "Grouping/paged-groups",
                    c =>
                        L(c)
                            .Orders.GroupBy(o => o.CustomerId)
                            .Select(g => new { g.Key, N = g.Count() })
                            .Where(x => x.N > n)
                            .OrderBy(x => x.N)
                            .Skip(s)
                            .Take(n),
                    TerminalOperator.ToList
                ),
                (
                    "Grouping/terminal",
                    c => L(c).Orders.GroupBy(o => o.CustomerId).Select(g => g.Sum(o => o.Total)),
                    TerminalOperator.Max
                ),
                (
                    "Grouping/subquery",
                    c =>
                    {
                        Led.LedgerContext l = L(c);
                        return l
                            .Orders.GroupBy(o => o.PlacedOn.Year)
                            .Select(g => new
                            {
                                g.Key,
                                N = g.Count(),
                                Others = l.Orders.Count(o => o.PlacedOn.Year == g.Key && o.Total > t),
                            });
                    },
                    TerminalOperator.ToList
                ),
                (
                    "Sets/operations",
                    c =>
                        L(c)
                            .Customers.Where(x => x.Name != name)
                            .Select(x => x.Name)
                            .Union(L(c).Customers.Where(x => x.MinTotal > t).Select(x => x.Name))
                            .Concat(L(c).Orders.Where(o => o.Total > t).Select(o => o.Note!))
                            .Intersect(L(c).Customers.Select(x => x.Name))
                            .Except(L(c).Customers.OrderBy(x => x.Name).Take(n).Select(x => x.Name)),
                    TerminalOperator.ToList
                ),
                (
                    "Sets/entities",
                    c => L(c).Customers.Where(x => x.MinTotal > t).Union(L(c).Customers.Where(x => x.Name == name)).Skip(s),
                    TerminalOperator.ToList
                ),
                (
                    "Subqueries/predicates",
                    c =>
                    {
                        Led.LedgerContext l = L(c);
                        return l
                            .Customers.Where(x =>
                                x.Orders.Any(o => o.Total > t)
                                && x.Orders.All(o => o.Note != name)
                                && x.Orders.Count() > n
                                && l.Customers.Where(y => y.MinTotal > t).Select(y => (int?)y.Id).Contains(x.Id)
                            )
                            .Select(x => x.Id);
                    },
                    TerminalOperator.ToList
                ),
                (
                    "Subqueries/scalars",
                    c =>
                        L(c)
                            .Customers.Select(x => new
                            {
                                N = x.Orders.Count(o => o.Total > t),
                                Sum = x.Orders.OrderBy(o => o.PlacedOn).Skip(s).Take(n).Sum(o => o.Total),
                                Statuses = x.Orders.Select(o => o.Status).Distinct().Count(),
                                Latest = x.Orders.OrderByDescending(o => o.PlacedOn).Select(o => o.Total).FirstOrDefault(),
                                Above = x.Orders.First(o => o.Total > t).Id,
                                Only = x.Orders.Where(o => o.Total > t).Select(o => o.Total).SingleOrDefault(),
                            }),
                    TerminalOperator.ToList
                ),
                (
                    "Subqueries/group-join",
                    c =>
                        L(c)
                            .Customers.GroupJoin(
                                L(c).Orders.Where(o => o.Total > t),
                                x => (int?)x.Id,
                                o => o.CustomerId,
                                (x, orders) => new { x.Name, N = orders.Count() }
                            ),
                    TerminalOperator.ToList
                ),
                (
                    "Captured/predicate",
                    c =>
                    {
                        IQueryable<Led.Order> recent = L(c).Orders.Where(o => o.PlacedOn > since);
                        IQueryable<Led.Order> large = L(c).Orders.Where(o => o.Total > t && recent.Any(r => r.Id == o.Id));
                        return L(c).Customers.Where(x => large.Any(o => o.CustomerId == x.Id)).Select(x => x.Id);
                    },
                    TerminalOperator.ToList
                ),
                (
                    "Captured/source",
                    c =>
                    {
                        Led.LedgerContext l = L(c);
                        IQueryable<Led.Customer> named = l.Customers.Where(x => x.Name != name);
                        return named.SelectMany(x => l.Orders.Where(o => o.CustomerId == x.Id && o.Total > t));
                    },
                    TerminalOperator.ToList
                ),
                (
                    "Equality/entities",
                    c =>
                        L(c)
                            .Orders.Where(o => o.Customer == customer || o.Customer == o.Backup || o.Backup != customer)
                            .Select(o => o.Id),
                    TerminalOperator.ToList
                ),
                (
                    "Equality/contains",
                    c =>
                    {
                        Led.LedgerContext l = L(c);
                        return l
                            .Customers.Where(x => x.Orders.Contains(order) || l.Orders.Where(o => o.Total > t).Contains(order))
                            .Select(x => x.Id);
                    },
                    TerminalOperator.ToList
                ),
                (
                    "Subqueries/composed",
                    c =>
                    {
                        Led.LedgerContext l = L(c);
                        return l.Customers.Select(x => new
                        {
                            Quantity = x
                                .Orders.Join(l.Lines, o => o.Id, li => li.OrderId, (o, li) => li.Quantity)
                                .Where(q => q > n)
                                .Sum(),
                            Statuses = x.Orders.Where(o => o.Total > t).GroupBy(o => o.Status).Count(),
                        });
                    },
                    TerminalOperator.ToList
                ),
                (
                    "Subqueries/wrapped",
                    c =>
                        L(c)
                            .Customers.Where(x =>
                                x.Orders.OrderBy(o => o.Id).Take(n).All(o => o.Total > t)
                                && x.Orders.OrderBy(o => o.Id).Skip(s).Contains(order)
                            )
                            .Select(x => x.Id),
                    TerminalOperator.ToList
                ),
                (
                    "Positions/paged-inner",
                    c => L(c).Customers.SelectMany(x => x.Orders.Where(o => o.Total > t).OrderBy(o => o.Id).Skip(s).Take(n)),
                    TerminalOperator.ToList
                ),
                (
                    "Positions/default",
                    c => L(c).Customers.SelectMany(x => x.Orders.OrderByDescending(o => o.PlacedOn).Take(n).DefaultIfEmpty()),
                    TerminalOperator.ToList
                ),
                (
                    "Projections/collections",
                    c =>
                        L(c)
                            .Customers.Where(x => x.Name != name)
                            .Select(x => new
                            {
                                x.Name,
                                Orders = x.Orders.Where(o => o.Total > t).OrderBy(o => o.PlacedOn).Skip(s).Take(n).ToList(),
                                Notes = x.Orders.Where(o => o.Total > x.MinTotal).Select(o => o.Note).ToArray(),
                            }),
                    TerminalOperator.ToList
                ),
                (
                    "Projections/one-element",
                    c =>
                        L(c)
                            .Customers.Select(x => new
                            {
                                x.Name,
                                Latest = x.Orders.Where(o => o.Total > t).OrderByDescending(o => o.PlacedOn).FirstOrDefault(),
                            }),
                    TerminalOperator.ToList
                ),
                (
                    "Projections/after-the-select",
                    c =>
                        L(c)
                            .Customers.Select(x => new { x.Name, Orders = x.Orders.OrderBy(o => o.Id).ToList() })
                            .Where(x => x.Name != name)
                            .OrderBy(x => x.Name)
                            .Skip(s)
                            .Take(n),
                    TerminalOperator.ToList
                ),
                (
                    "Projections/first",
                    c => L(c).Customers.OrderBy(x => x.Id).Select(x => new { x.Name, x.Orders }),
                    TerminalOperator.First
                ),
                (
                    "Groups/elements",
                    c =>
                        L(c)
                            .Orders.Where(o => o.Total > t)
                            .GroupBy(o => o.CustomerId)
                            .Select(g => new
                            {
                                g.Key,
                                Top = g.OrderByDescending(o => o.Total).Take(n).ToList(),
                                Best = g.OrderByDescending(o => o.Total).First(),
                                BestTotal = g.OrderByDescending(o => o.Total).First().Total,
                            }),
                    TerminalOperator.ToList
                ),
                (
                    "Groups/result-selector",
                    c =>
                        L(c)
                            .Orders.GroupBy(
                                o => o.CustomerId,
                                (k, g) => new { Key = k, Top = g.Where(o => o.Total > t).OrderBy(o => o.Total).Take(n).ToList() }
                            ),
                    TerminalOperator.ToList
                ),
                (
                    "Projections/concatenated",
                    c =>
                        L(c)
                            .Customers.Where(x => x.Name != name)
                            .Concat(L(c).Customers.Where(x => x.MinTotal > t))
                            .Select(x => new { x.Name, x.Orders }),
                    TerminalOperator.ToList
                ),
                (
                    "Groups/year",
                    c =>
                        L(c)
                            .Orders.GroupBy(o => o.PlacedOn.Year)
                            .Select(g => new
                            {
                                g.Key,
                                N = g.Count(),
                                Items = g.ToList(),
                            })
                            .Where(x => x.N > n),
                    TerminalOperator.ToList
                ),
                (
                    "Grouping/filtered",
                    c =>
                        L(c)
                            .Orders.GroupBy(o => o.CustomerId)
                            .Select(g => new
                            {
                                Sum = g.Where(o => o.Total > t).Sum(o => o.Total),
                                Most = g.Select(o => o.Total).Distinct().Max(),
                                Noted = g.Where(o => o.Total > t).Where(o => o.Note != name).Count(),
                            }),
                    TerminalOperator.ToList
                ),
                (
                    "Grouping/composed",
                    c =>
                        L(c)
                            .Orders.GroupBy(o => o.CustomerId)
                            .Select(g => new { g.Key, N = g.Count() })
                            .Where(x => x.N > n)
                            .Join(L(c).Customers, x => x.Key, y => (int?)y.Id, (x, y) => new { y.Name, x.N }),
                    TerminalOperator.ToList
                ),
                (
                    "Subqueries/outer-joins",
                    c =>
                    {
                        Led.LedgerContext l = L(c);
                        return l
                            .Orders.Where(o =>
                                o.Customer!.Orders.Any(x => x.Total > t)
                                && l.Customers.Where(y => y.Name != name).Select(y => y.Name).Contains(o.Customer!.Name)
                            )
                            .Select(o => o.Id);
                    },
                    TerminalOperator.ToList
                ),
                (
                    "Subqueries/wrapped-any",
                    c =>
                        L(c)
                            .Customers.Where(x =>
                                x.Orders.OrderBy(o => o.Id).Take(n).Any(o => o.Total > t)
                                && x.Orders.Select(o => o.Status).Distinct().Contains(status)
                            )
                            .Select(x => x.Id),
                    TerminalOperator.ToList
                ),
                (
                    "Subqueries/paged-set",
                    c =>
                    {
                        Led.LedgerContext l = L(c);
                        return l
                            .Orders.Where(o =>
                                l.Customers.OrderBy(y => y.Id).Skip(s).Take(n).Select(y => (int?)y.Id).Contains(o.CustomerId)
                            )
                            .Select(o => o.Id);
                    },
                    TerminalOperator.ToList
                ),
                (
                    "Subqueries/group-join-paged",
                    c =>
                        L(c)
                            .Customers.GroupJoin(
                                L(c).Orders.OrderBy(o => o.Id).Take(n),
                                x => (int?)x.Id,
                                o => o.CustomerId,
                                (x, orders) => new { x.Name, N = orders.Count(o => o.Total > t) }
                            ),
                    TerminalOperator.ToList
                ),
                (
                    "Subqueries/contains-null",
                    c => L(c).Customers.Where(x => x.Orders.Contains(none!)).Select(x => x.Id),
                    TerminalOperator.ToList
                ),
                (
                    "Subqueries/first",
                    c =>
                        L(c)
                            .Customers.Select(x => new
                            {
                                Total = x.Orders.OrderBy(o => o.Id).First().Total,
                                Large = x.Orders.Select(o => o.Total > t).FirstOrDefault(),
                                Name = x.Orders.First().Customer!.Name,
                            }),
                    TerminalOperator.ToList
                ),
                (
                    "Subqueries/single",
                    c =>
                        L(c)
                            .Customers.Select(x =>
                                x.Orders.Where(o => o.Total > t).OrderBy(o => o.Id).Select(o => o.Total).Single()
                            ),
                    TerminalOperator.ToList
                ),
                (
                    "Sets/operands",
                    c =>
                        L(c)
                            .Customers.OrderBy(x => x.Name)
                            .Take(n)
                            .Select(x => x.Name)
                            .Union(L(c).Customers.OrderBy(x => x.Name).Select(x => x.Name))
                            .Where(x => x != name)
                            .OrderBy(x => x)
                            .Take(n),
                    TerminalOperator.ToList
                ),
                (
                    "Sets/in-a-subquery",
                    c =>
                        L(c)
                            .Customers.Select(x =>
                                x.Orders.Where(o => o.Total > t)
                                    .Select(o => o.Total)
                                    .Union(x.Orders.Select(o => x.MinTotal))
                                    .Count()
                            ),
                    TerminalOperator.ToList
                ),
                (
                    "Sets/include",
                    c =>
                        L(c)
                            .Customers.Where(x => x.MinTotal > t)
                            .Concat(L(c).Customers.Where(x => x.Name != name))
                            .Include(x => x.Orders),
                    TerminalOperator.ToList
                ),
                (
                    "Equality/values",
                    c =>
                        L(c)
                            .Orders.Where(o => o.Customer != customer || o.Customer!.Equals(customer) || o.Customer == nobody)
                            .Select(o => o.Id),
                    TerminalOperator.ToList
                ),
                ("Equality/root", c => L(c).Customers.Where(x => x == customer).Select(x => x.Id), TerminalOperator.ToList),
                (
                    "Projections/composed",
                    c =>
                        L(c)
                            .Customers.Select(x =>
                                x.Orders.Where(o => o.Backup!.Name == name && o.Total > x.MinTotal)
                                    .Select(o => o.Backup!.Name)
                                    .ToList()
                            ),
                    TerminalOperator.ToList
                ),
                (
                    "Projections/identity",
                    c =>
                        L(c)
                            .Customers.Join(L(c).Orders, x => (int?)x.Id, o => o.CustomerId, (x, o) => x)
                            .Take(n)
                            .Where(x => x.MinTotal > t)
                            .Select(x => new { x.Name, x.Orders }),
                    TerminalOperator.ToList
                ),
                (
                    "Projections/dropped",
                    c =>
                        L(c)
                            .Customers.Select(x => new { x.Name, Orders = x.Orders.OrderBy(o => o.Id).ToList() })
                            .Where(x => x.Name != name)
                            .OrderBy(x => x.Name)
                            .Skip(s),
                    TerminalOperator.Count
                ),
                (
                    "Projections/untracked",
                    c =>
                        L(c)
                            .Customers.Where(x => x.Name != name)
                            .Select(x => new { x.Name, Orders = x.Orders.Where(o => o.Total > t).ToList() })
                            .AsNoTracking(),
                    TerminalOperator.ToList
                ),
            ];
            return cases
                .Select(c => new KeyValuePair<string, GateCase>(
                    c.Name,
                    new GateCase(LedgerOracle.Offline, context => c.Query(context).Expression, c.Terminal)
                ))
                .Append(
                    new(
                        "Positions/skip-navigation",
                        new GateCase(
                            Blog,
                            context =>
                                context
                                    .Set<Rel.Post>()
                                    .SelectMany(p => p.Tags.Where(tag => tag.Label != name).OrderBy(tag => tag.Label).Take(n))
                                    .Expression,
                            TerminalOperator.ToList
                        )
                    )
                );
        }
    }

    // Every statement form of relationships: navigation access, LINQ joins, single, filtered and split includes, and the
    // queries of explicit loads, each with values of the application where the form takes them.
    private static IEnumerable<KeyValuePair<string, GateCase>> RelationshipQueries
    {
        get
        {
            string name = "Ann";
            string label = "x";
            int id = 3;
            int? customer = 5;
            int skip = 1;
            int take = 2;
            decimal total = 5m;
            DateTimeOffset since = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

            static IQueryable<Rel.Customer> Graph(DbContext c) =>
                c.Set<Rel.Customer>().Include(x => x.Orders).ThenInclude(o => o.Lines).Include(x => x.Profile);

            (string Name, Func<DbContext> Open, Func<DbContext, IQueryable> Query, TerminalOperator Terminal)[] cases =
            [
                (
                    "Navigations/reference",
                    Shop,
                    c =>
                        c.Set<Rel.Order>()
                            .Where(o => o.Customer.Name == name && o.Customer.Id > id && o.PlacedOn > since)
                            .OrderBy(o => o.Customer.Name)
                            .Select(o => o.Customer.Name),
                    TerminalOperator.ToList
                ),
                (
                    "Navigations/chain",
                    Shop,
                    c => c.Set<Rel.Line>().Where(l => l.Order.Customer.Name == name).Select(l => l.LineNo),
                    TerminalOperator.ToList
                ),
                (
                    "Navigations/one-to-one",
                    Shop,
                    c => c.Set<Rel.Customer>().Where(x => x.Profile!.Bio == name || x.Passport != null).Select(x => x.Id),
                    TerminalOperator.ToList
                ),
                (
                    "Navigations/paged",
                    Shop,
                    c => c.Set<Rel.Order>().Skip(skip).Where(o => o.Customer.Name == name).Select(o => o.Id),
                    TerminalOperator.ToList
                ),
                (
                    "Navigations/element",
                    Shop,
                    c => c.Set<Rel.Note>().Select(n => n.Customer).Where(x => x != null && x.Name != name),
                    TerminalOperator.ToList
                ),
                (
                    "Navigations/shadow",
                    Shop,
                    c => c.Set<Rel.Note>().Where(n => EF.Property<int?>(n, "CustomerId") == customer).Select(n => n.Id),
                    TerminalOperator.ToList
                ),
                (
                    "Joins/inner",
                    Shop,
                    c =>
                        c.Set<Rel.Order>()
                            .Join(c.Set<Rel.Customer>(), o => o.CustomerId, x => x.Id, (o, x) => new { o, x })
                            .Where(p => p.x.Name == name && p.o.Total > total)
                            .OrderBy(p => p.o.Total)
                            .Select(p => new { p.o.Id, p.x.Name })
                            .Skip(skip)
                            .Take(take),
                    TerminalOperator.ToList
                ),
                (
                    "Joins/inner-count",
                    Shop,
                    c =>
                        c.Set<Rel.Order>()
                            .Join(c.Set<Rel.Customer>().Where(x => x.Name == name), o => o.CustomerId, x => x.Id, (o, x) => o)
                            .Where(o => o.Total > total),
                    TerminalOperator.Count
                ),
                (
                    "Joins/paged-outer",
                    Shop,
                    c =>
                        c.Set<Rel.Order>()
                            .Where(o => o.Total > total)
                            .OrderBy(o => o.Id)
                            .Take(take)
                            .Join(c.Set<Rel.Customer>(), o => o.CustomerId, x => x.Id, (o, x) => x.Name),
                    TerminalOperator.ToList
                ),
                (
                    "Joins/paged-inner",
                    Shop,
                    c =>
                        c.Set<Rel.Order>()
                            .Join(
                                c.Set<Rel.Customer>().Where(x => x.Name != name).OrderBy(x => x.Name).Skip(skip).Take(take),
                                o => o.CustomerId,
                                x => x.Id,
                                (o, x) => x.Name
                            ),
                    TerminalOperator.ToList
                ),
                (
                    "Joins/left",
                    Shop,
                    c =>
                        c.Set<Rel.Customer>()
                            .GroupJoin(c.Set<Rel.Order>(), x => x.Id, o => o.CustomerId, (x, g) => new { x, g })
                            .SelectMany(p => p.g.DefaultIfEmpty(), (p, o) => new { p.x.Name, o!.Id })
                            .Where(p => p.Name != name),
                    TerminalOperator.ToList
                ),
                (
                    "Joins/collection",
                    Shop,
                    c =>
                        c.Set<Rel.Customer>()
                            .SelectMany(x => x.Orders.Where(o => o.Total > total), (x, o) => new { x.Name, o.Id })
                            .Where(p => p.Name != name),
                    TerminalOperator.ToList
                ),
                (
                    "Joins/collection-left",
                    Shop,
                    c =>
                        c.Set<Rel.Customer>()
                            .SelectMany(
                                x => x.Orders.Where(o => o.Total > total).DefaultIfEmpty(),
                                (x, o) => new { x.Name, o!.Id }
                            ),
                    TerminalOperator.ToList
                ),
                (
                    "Joins/skip",
                    Blog,
                    c =>
                        c.Set<Rel.Post>()
                            .SelectMany(p => p.Tags.DefaultIfEmpty(), (p, t) => new { p.Title, t!.Label })
                            .Where(p => p.Label != label),
                    TerminalOperator.ToList
                ),
                (
                    "Joins/captured",
                    Shop,
                    c =>
                    {
                        DbSet<Rel.Order> orders = c.Set<Rel.Order>();
                        return c.Set<Rel.Customer>()
                            .SelectMany(
                                x => orders.Where(o => o.CustomerId == x.Id && o.Total > total).DefaultIfEmpty(),
                                (x, o) => new { x.Name, o!.Id }
                            );
                    },
                    TerminalOperator.ToList
                ),
                (
                    "Joins/cross",
                    Shop,
                    c =>
                    {
                        DbSet<Rel.Order> orders = c.Set<Rel.Order>();
                        return c.Set<Rel.Customer>()
                            .SelectMany(x => orders, (x, o) => new { x.Name, o.Total })
                            .Where(p => p.Total > total);
                    },
                    TerminalOperator.ToList
                ),
                (
                    "Joins/composite",
                    Tree,
                    c =>
                        c.Set<Rel.Folder>()
                            .Join(
                                c.Set<Rel.Folder>(),
                                a => new { P = a.ParentId, a.Id },
                                b => new { P = b.ParentId, b.Id },
                                (a, b) => b.Id
                            )
                            .Where(x => x > id),
                    TerminalOperator.ToList
                ),
                ("Includes/graph", Shop, c => Graph(c).Where(x => x.Name != name).OrderBy(x => x.Name), TerminalOperator.ToList),
                (
                    "Includes/reference",
                    Shop,
                    c => c.Set<Rel.Order>().Include(o => o.Customer).Where(o => o.Total > total).Take(take),
                    TerminalOperator.ToList
                ),
                (
                    "Includes/skip",
                    Blog,
                    c => c.Set<Rel.Post>().Include(p => p.Tags).Where(p => p.Title != label),
                    TerminalOperator.ToList
                ),
                (
                    "Includes/paged",
                    Shop,
                    c =>
                        c.Set<Rel.Customer>()
                            .Include(x => x.Orders)
                            .Where(x => x.Name != name)
                            .OrderBy(x => x.Name)
                            .Skip(skip)
                            .Take(take),
                    TerminalOperator.ToList
                ),
                (
                    "Includes/first",
                    Shop,
                    c => c.Set<Rel.Customer>().Include(x => x.Orders).Where(x => x.Name == name),
                    TerminalOperator.First
                ),
                (
                    "Includes/filtered",
                    Shop,
                    c =>
                        c.Set<Rel.Customer>()
                            .Include(x => x.Orders.Where(o => o.Total > total).OrderBy(o => o.PlacedOn).Skip(skip).Take(take))
                                .ThenInclude(o => o.Lines),
                    TerminalOperator.ToList
                ),
                (
                    "Includes/filtered-skip",
                    Blog,
                    c => c.Set<Rel.Post>().Include(p => p.Tags.Where(t => t.Label != label).Skip(skip)),
                    TerminalOperator.ToList
                ),
                ("Splits/graph", Shop, c => Graph(c).Where(x => x.Name != name).AsSplitQuery(), TerminalOperator.ToList),
                (
                    "Splits/paged",
                    Shop,
                    c =>
                        c.Set<Rel.Customer>()
                            .Include(x => x.Orders)
                            .Where(x => x.Name != name)
                            .OrderBy(x => x.Name)
                            .Skip(skip)
                            .Take(take)
                            .AsSplitQuery(),
                    TerminalOperator.ToList
                ),
                (
                    "Splits/filtered",
                    Shop,
                    c => c.Set<Rel.Customer>().Include(x => x.Orders.Where(o => o.Total > total).Take(take)).AsSplitQuery(),
                    TerminalOperator.ToList
                ),
                (
                    "Splits/skip",
                    Blog,
                    c => c.Set<Rel.Post>().Include(p => p.Tags).Where(p => p.Title != label).AsSplitQuery(),
                    TerminalOperator.ToList
                ),
                (
                    "Loads/reference",
                    Shop,
                    c => c.Attach(new Rel.Order { Id = 10, CustomerId = 7 }).Reference(o => o.Customer).Query(),
                    TerminalOperator.ToList
                ),
                (
                    "Loads/one-to-one",
                    Shop,
                    c => c.Attach(new Rel.Customer { Id = 7 }).Reference(x => x.Profile).Query(),
                    TerminalOperator.ToList
                ),
                (
                    "Loads/collection",
                    Shop,
                    c => c.Attach(new Rel.Customer { Id = 7 }).Collection(x => x.Orders).Query().Where(o => o.Total > total),
                    TerminalOperator.ToList
                ),
                (
                    "Loads/skip",
                    Blog,
                    c => c.Attach(new Rel.Post { Id = 7 }).Collection(p => p.Tags).Query(),
                    TerminalOperator.ToList
                ),
            ];
            return cases.Select(c => new KeyValuePair<string, GateCase>(
                c.Name,
                new GateCase(c.Open, context => c.Query(context).Expression, c.Terminal)
            ));
        }
    }

    // Every bulk statement form (spec §3.2): one case per statement the golden tests of BulkGoldenTests and
    // BulkKeyedGoldenTests translate, direct and keyed, each with values of the application where the form takes them.
    private static IEnumerable<KeyValuePair<string, GateCase>> BulkQueries
    {
        get
        {
            Bank.AccountStatus s = Bank.AccountStatus.Frozen;
            decimal rate = 1.5m;
            decimal floor = 10m;
            decimal over = 100m;
            string note = "raised";
            string region = "west";
            string n = "north";
            string title = "draft";
            int level = 2;
            int skip = 2;
            int take = 3;
            DateTime cutoff = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
            List<KeyValuePair<string, GateCase>> cases = [];

            void Update<T>(string name, Func<Bank.BankContext, IQueryable<T>> source, Action<UpdateSettersBuilder<T>> set) =>
                cases.Add(
                    new(
                        "Bulk/" + name,
                        new GateCase(
                            Bank.BankContext.Offline,
                            context =>
                            {
                                var builder = new UpdateSettersBuilder<T>();
                                set(builder);
                                return builder.Apply(source((Bank.BankContext)context).Expression);
                            },
                            TerminalOperator.ExecuteUpdate
                        )
                    )
                );
            void Delete<T>(string name, Func<Bank.BankContext, IQueryable<T>> source) =>
                cases.Add(
                    new(
                        "Bulk/" + name,
                        new GateCase(
                            Bank.BankContext.Offline,
                            context => source((Bank.BankContext)context).Expression,
                            TerminalOperator.ExecuteDelete
                        )
                    )
                );
            // One source of accounts as an update and as a delete.
            void Accounts(string name, Func<Bank.BankContext, IQueryable<Bank.Account>> source)
            {
                Update(name + "-update", source, set => set.SetProperty(a => a.Note, a => a.Owner));
                Delete(name + "-delete", source);
            }
            void Raise(UpdateSettersBuilder<Bank.Account> set) =>
                set.SetProperty(a => a.Balance, a => a.Balance * rate).SetProperty(a => a.Note, note);
            IQueryable<Bank.Account> Frozen(Bank.BankContext b) => b.Accounts.Where(a => a.Status == s);
            IQueryable<Bank.Account> Rich(Bank.BankContext b) => b.Accounts.Where(a => a.Balance > floor);
            IQueryable<Bank.Account> Northern(Bank.BankContext b) => b.Accounts.Where(a => a.Branch!.Name == n);
            IQueryable<Bank.Account> Raw(Bank.BankContext b) =>
                b.Accounts.FromSql($"SELECT * FROM \"Accounts\"").Where(a => a.Balance > floor);

            Update("direct-filtered", Frozen, Raise);
            Update("direct-all", b => b.Accounts, Raise);
            Update("direct-no-tracking", b => Frozen(b).AsNoTracking(), Raise);
            Update("direct-split", b => Frozen(b).AsSplitQuery(), Raise);
            Update("direct-single", b => Frozen(b).AsSingleQuery(), Raise);
            Update("direct-ordered", b => Frozen(b).OrderBy(a => a.Owner), Raise);
            Delete("direct-delete-filtered", b => b.Entries.Where(e => e.At < cutoff));
            Delete("direct-delete-all", b => b.Entries);
            Delete("direct-delete-status", Frozen);
            Delete("direct-delete-no-tracking", b => Frozen(b).AsNoTracking());
            Delete("direct-delete-split", b => Frozen(b).AsSplitQuery());
            Delete("direct-delete-single", b => Frozen(b).AsSingleQuery());
            Delete("direct-delete-ordered", b => Frozen(b).OrderBy(a => a.Owner));
            Update(
                "direct-subqueries",
                b => b.Accounts.Where(a => a.Entries.Any(e => e.Amount > over)),
                set => set.SetProperty(a => a.Balance, a => a.Entries.Sum(e => e.Amount))
            );
            Update("direct-shadow", b => b.Accounts, set => set.SetProperty(a => EF.Property<string?>(a, "Region"), region));
            Update("direct-enum", b => b.Accounts, set => set.SetProperty(a => a.Status, Bank.AccountStatus.Closed));
            Update("direct-null", b => b.Accounts, set => set.SetProperty(a => a.Note, (string?)null));
            Update("direct-key", b => b.Accounts, set => set.SetProperty(a => a.Id, a => a.Id + 1000));
            Update("direct-date", b => b.Entries, set => set.SetProperty(e => e.At, cutoff));
            Update("direct-column", b => b.Accounts, set => set.SetProperty(a => a.Note, a => a.Owner));
            Delete("include-none", b => b.Accounts.Where(a => a.Balance < floor));
            Delete("include-collection", b => b.Accounts.Include(a => a.Entries).Where(a => a.Balance < floor));
            Delete(
                "include-filtered",
                b => b.Accounts.Include(a => a.Entries.Where(e => e.Amount > floor)).Where(a => a.Balance < floor)
            );
            Delete(
                "include-chain",
                b => b.Accounts.Include(a => a.Branch).ThenInclude(branch => branch!.Accounts).Where(a => a.Balance < floor)
            );
            Update("keyless-update", b => b.AuditLines.Where(l => l.Level > level), set => set.SetProperty(l => l.Text, "kept"));
            Delete("keyless-delete", b => b.AuditLines.Where(l => l.Level > level));

            Update("keyed-target", Northern, set => set.SetProperty(a => a.Balance, a => a.Balance * rate));
            Update("keyed-target-column", Northern, set => set.SetProperty(a => a.Note, a => a.Owner));
            Update("keyed-target-shadow", Northern, set => set.SetProperty(a => EF.Property<string?>(a, "Region"), region));
            Update(
                "keyed-target-case",
                Northern,
                set => set.SetProperty(a => a.Note, a => a.Note == null ? a.Owner : a.Note + EF.Property<string?>(a, "Region"))
            );
            Update("keyed-joined", b => b.Accounts, set => set.SetProperty(a => a.Note, a => a.Branch!.Name));
            Update("keyed-joined-required", b => b.Entries, set => set.SetProperty(e => e.Amount, e => e.Account.Balance));
            Update("keyed-both", b => b.Accounts, set => set.SetProperty(a => a.Balance, a => a.Balance * a.Branch!.Rate));
            Update(
                "keyed-both-shared",
                b => b.Accounts,
                set =>
                    set.SetProperty(a => a.Balance, a => a.Balance * a.Branch!.Rate)
                        .SetProperty(a => a.Note, a => a.Branch!.Rate > floor ? a.Branch!.Name : a.Owner)
            );
            Update(
                "keyed-self-join",
                b => b.Documents.Where(d => d.Replaces!.Title == title),
                set => set.SetProperty(d => d.Title, d => d.Replaces!.Title).SetProperty(d => d.Tag, d => d.Title)
            );
            Update("keyed-collection", Northern, set => set.SetProperty(a => a.Balance, a => a.Entries.Sum(e => e.Amount)));
            Update(
                "keyed-collection-navigation",
                Northern,
                set =>
                    set.SetProperty(
                        a => a.Balance,
                        a => a.Entries.Where(e => e.Amount > floor && e.Amount > a.Branch!.Rate).Sum(e => e.Amount + a.Balance)
                    )
            );
            Update("keyed-collection-joined", Northern, set => set.SetProperty(a => a.Version, a => a.Branch!.Accounts.Count()));
            Update(
                "keyed-row-number",
                b => b.Accounts,
                set =>
                    set.SetProperty(
                        a => a.Balance,
                        a =>
                            a.Branch!.Accounts.SelectMany(other => other.Entries.OrderByDescending(e => e.At).Take(take))
                                .Sum(e => e.Amount)
                    )
            );
            Update(
                "keyed-source-subquery",
                b => b.Accounts.Where(a => a.Branch!.Name == n && a.Entries.Any()),
                set => set.SetProperty(a => a.Note, a => a.Owner)
            );
            Update(
                "keyed-numbering",
                b => b.Accounts.Where(a => a.Branch!.Name == n && a.Balance > floor),
                set =>
                    set.SetProperty(a => a.Balance, a => a.Balance * rate)
                        .SetProperty(a => a.Note, note)
                        .SetProperty(a => a.Version, a => a.Entries.Count(e => e.Amount > over))
            );
            Accounts("paged", b => b.Accounts.OrderBy(a => a.Id).Skip(skip).Take(take));
            Accounts("paged-then-filtered", b => b.Accounts.OrderBy(a => a.Id).Take(take).Where(a => a.Balance > floor));
            Accounts("distinct", b => Rich(b).Distinct());
            Accounts("concat", b => Rich(b).Concat(Frozen(b)));
            Accounts("union", b => Rich(b).Union(Frozen(b)));
            Accounts("select-many", b => b.Branches.Where(branch => branch.Name == n).SelectMany(branch => branch.Accounts));
            Accounts("raw", Raw);
            Update(
                "pairs-update",
                b => b.Pairs.OrderBy(p => p.Left).Take(take),
                set => set.SetProperty(p => p.Label, p => p.Label)
            );
            Delete("pairs-delete", b => b.Pairs.OrderBy(p => p.Left).Take(take));
            Update("raw-snapshot", Raw, set => set.SetProperty(a => a.Balance, a => a.Balance * rate));
            Update(
                "raw-snapshot-columns",
                Raw,
                set =>
                    set.SetProperty(a => a.Balance, a => a.Balance * rate)
                        .SetProperty(a => a.Note, a => a.Owner)
                        .SetProperty(a => a.Version, a => a.Entries.Count() + a.Version)
            );
            Update(
                "raw-operand",
                b => Rich(b).Concat(b.Accounts.FromSql($"SELECT * FROM \"Accounts\"")),
                set => set.SetProperty(a => a.Balance, a => a.Balance * rate)
            );
            Update(
                "raw-paged",
                b => Raw(b).OrderBy(a => a.Id).Take(take).Where(a => a.Owner != null),
                set => set.SetProperty(a => a.Balance, a => a.Balance * rate)
            );
            Update(
                "raw-elsewhere",
                b => b.Branches.FromSql($"SELECT * FROM \"Branches\" WHERE \"Name\" = {n}").SelectMany(branch => branch.Accounts),
                set => set.SetProperty(a => a.Balance, a => a.Balance * rate)
            );
            Accounts("unordered-page", b => b.Accounts.Take(take));
            Delete("ordered-page-delete", b => b.Accounts.OrderBy(a => a.Id).Take(take));
            Accounts("ordered-keyed", b => b.Accounts.OrderBy(a => a.Owner).Where(a => a.Branch!.Name == n));
            Update(
                "page-by-joined",
                b => b.Accounts.OrderBy(a => a.Branch!.Name).ThenBy(a => a.Id).Take(take),
                set => set.SetProperty(a => a.Balance, a => a.Balance * a.Branch!.Rate)
            );
            Update(
                "paged-value",
                b => b.Accounts.OrderBy(a => a.Id).Skip(skip).Take(take),
                set => set.SetProperty(a => a.Balance, a => a.Balance * rate)
            );
            string prefix = "N";
            string[] names = ["north", "south"];
            Update("value-length", b => b.Accounts, set => set.SetProperty(a => a.Version, a => a.Branch!.Name.Length));
            Update(
                "value-like",
                b => b.Accounts,
                set => set.SetProperty(a => a.Note, a => a.Branch!.Name.StartsWith(prefix) ? a.Owner : a.Note)
            );
            Update(
                "value-any",
                b => b.Accounts,
                set => set.SetProperty(a => a.Note, a => names.Contains(a.Branch!.Name) ? a.Owner : a.Note)
            );
            Update("value-cast", b => b.Accounts, set => set.SetProperty(a => a.Balance, a => (decimal)a.Branch!.Id));
            Update(
                "value-date-part-of-subquery",
                b => b.Accounts,
                set => set.SetProperty(a => a.Version, a => a.Entries.Max(e => e.At).Year + a.Branch!.Id)
            );
            Update(
                "value-filtered-aggregate",
                b => b.Accounts,
                set =>
                    set.SetProperty(
                        a => a.Version,
                        a =>
                            a.Entries.GroupBy(e => e.AccountId).Select(g => g.Count(e => e.Amount > a.Balance)).FirstOrDefault()
                            + a.Branch!.Id
                    )
            );
            Update("value-date-part", b => b.Entries, set => set.SetProperty(e => e.Amount, e => e.At.Year * e.Account.Balance));
            Update(
                "value-date-truncate",
                b => b.Entries,
                set => set.SetProperty(e => e.At, e => e.At.Date).SetProperty(e => e.Amount, e => e.Account.Balance)
            );
            return cases;
        }
    }

    // Every raw query API, uncomposed and composed, with a hole of each kind a raw text takes (A3); the caller's text
    // holds no literal and quotes only model names and the scalar column "Value".
    private static IEnumerable<KeyValuePair<string, GoldenQuery>> RawQueries
    {
        get
        {
            string name = "Ada";
            int age = 30;
            decimal balance = 12.5m;
            DateTime created = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            Status level = Status.Gold;
            int[] ids = [3, 4];
            bool active = true;
            long points = 40L;
            double score = 0.5;
            Guid external = Guid.Parse("0f0f0000-0000-0000-0000-000000000001");
            int low = 5;

            IQueryable<Patron> FromSql(QueryShop shop) =>
                shop.Patrons.FromSql(
                    $"SELECT * FROM \"Patrons\" WHERE \"Name\" = {name} AND \"Age\" > {age} AND \"Balance\" < {balance} AND \"Created\" < {created} AND \"Level\" = {level} AND \"Id\" = ANY({ids}) AND \"IsActive\" = {active}"
                );
            IQueryable<Patron> FromSqlRaw(QueryShop shop) =>
                shop.Patrons.FromSqlRaw(
                    "SELECT * FROM \"Patrons\" WHERE \"Name\" = {0} AND \"Points\" > {1} AND \"Id\" = ANY({2}) AND \"Level\" <> {3}",
                    name,
                    points,
                    ids,
                    level
                );
            IQueryable<int> SqlQuery(QueryShop shop) =>
                shop.Database.SqlQuery<int>(
                    $"SELECT \"Age\" AS \"Value\" FROM \"Patrons\" WHERE \"Points\" > {points} AND \"Score\" < {score} AND \"ExternalId\" <> {external}"
                );
            IQueryable<string> SqlQueryRaw(QueryShop shop) =>
                shop.Database.SqlQueryRaw<string>(
                    "SELECT \"Name\" AS \"Value\" FROM \"Patrons\" WHERE \"ExternalId\" = {0} AND \"Created\" > {1} AND \"Name\" <> {2}",
                    external,
                    created,
                    name
                );

            (string Name, Func<QueryShop, IQueryable> Query, TerminalOperator Terminal)[] cases =
            [
                ("FromSql", FromSql, TerminalOperator.ToList),
                (
                    "FromSql-composed",
                    shop => FromSql(shop).Where(p => p.Age < low).OrderBy(p => p.Id).Skip(1),
                    TerminalOperator.ToList
                ),
                ("FromSql-count", FromSql, TerminalOperator.Count),
                ("FromSqlRaw", FromSqlRaw, TerminalOperator.ToList),
                ("FromSqlRaw-composed", shop => FromSqlRaw(shop).Select(p => p.Balance), TerminalOperator.First),
                ("SqlQuery", SqlQuery, TerminalOperator.ToList),
                ("SqlQuery-composed", shop => SqlQuery(shop).Where(v => v > low), TerminalOperator.Any),
                ("SqlQueryRaw", SqlQueryRaw, TerminalOperator.ToList),
                ("SqlQueryRaw-composed", shop => SqlQueryRaw(shop).OrderBy(v => v).Take(2), TerminalOperator.ToList),
            ];
            return cases.Select(c => new KeyValuePair<string, GoldenQuery>(
                "Raw/" + c.Name,
                new GoldenQuery(shop => c.Query(shop).Expression, c.Terminal)
            ));
        }
    }

    public static TheoryData<string> CaseNames => [.. Cases.Keys];

    private sealed record GateCase(Func<DbContext> Open, Func<DbContext, Expression> Tree, TerminalOperator Terminal);

    [Fact]
    public void Every_golden_family_is_enumerated()
    {
        string[] families = [.. Cases.Keys.Select(name => name[..name.IndexOf('/', StringComparison.Ordinal)]).Distinct()];

        Assert.Equal(
            [
                "Bulk",
                "Captured",
                "Collections",
                "Conversions",
                "Dates",
                "Derivations",
                "Enums",
                "Equality",
                "Extras",
                "Forms",
                "Grouping",
                "Groups",
                "Includes",
                "Joins",
                "Loads",
                "Navigations",
                "Operators",
                "Orderings",
                "Positions",
                "Projections",
                "Raw",
                "Rewrites",
                "Selects",
                "Sets",
                "Splits",
                "Strings",
                "Subqueries",
                "Wrapping",
            ],
            families.Order(StringComparer.Ordinal)
        );
    }

    // A34: a message names the module's behaviour, never the epic that will change it.
    [Fact]
    public void No_message_names_an_epic()
    {
        string? repository = AppContext.BaseDirectory;
        while (repository is not null && !File.Exists(Path.Combine(repository, "src", "Darkraise", "Darkraise.csproj")))
            repository = Path.GetDirectoryName(repository);
        Assert.NotNull(repository);
        string root = Path.Combine(repository, "src", "Darkraise", "Data");
        List<string> found = [];
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(file);
            foreach (Match literal in CSharpString().Matches(text))
            {
                if (EpicName().IsMatch(literal.Value))
                    found.Add($"{Path.GetRelativePath(root, file)}: {literal.Value}");
            }
        }
        Assert.Empty(found);
    }

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void Every_value_is_a_parameter(string name)
    {
        GateCase golden = Cases[name];
        using DbContext context = golden.Open();
        Expression tree = golden.Tree(context);

        Substitution substitution = Substitute(tree, golden.Terminal, namedEnums: false);
        IReadOnlyList<(string Sql, IReadOnlyList<object?> Values)> statements;
        try
        {
            statements = context.QueryProvider.StatementsForTest(substitution.Tree, golden.Terminal);
        }
        catch (InvalidOperationException refused) when (refused.Message.Contains("has no member name", StringComparison.Ordinal))
        {
            // An enum stored by name refuses a value with no member name: the text enum's sentinel is a named member.
            substitution = Substitute(tree, golden.Terminal, namedEnums: true);
            statements = context.QueryProvider.StatementsForTest(substitution.Tree, golden.Terminal);
        }
        Assert.True(
            statements[0].Values.Count(value => value is bool) >= substitution.Booleans,
            $"{name}: a bool value is not a placeholder: {statements[0].Sql}"
        );

        HashSet<string> known = Identifiers(context);
        // SqlQuery<T> of a scalar reads the column "Value" (spec §3.6), which only a raw case's text names.
        if (name.StartsWith("Raw/", StringComparison.Ordinal))
            known.Add("Value");
        foreach ((string sql, _) in statements)
            AssertText(name, sql, substitution.Sentinels, known);
    }

    // The chained save (spec §3.5): its text is the module's, every value of the graph a placeholder, and each member's
    // read-back reached by name.
    [Fact]
    public async Task Chained_save_values_are_parameters()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [1L, 5, 1L, 10, 1L],
                    ]
                )
            ),
            ScriptStep.Ok()
        );
        await using var shop = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        var line = new Rel.Line { LineNo = 7_777_001, Item = "Z9q-1" };
        var order = new Rel.Order
        {
            Total = 7777.5m,
            PlacedOn = new DateTimeOffset(2099, 7, 7, 0, 0, 0, TimeSpan.Zero),
            Lines = [line],
        };
        shop.Add(new Rel.Customer { Name = "Z9q-0", Orders = [order] });

        Assert.Equal(3, await shop.SaveChangesAsync(TestContext.Current.CancellationToken));

        string chain = Assert.Single(source.Sent[0].Skip(1));
        Assert.StartsWith("WITH ", chain, StringComparison.Ordinal);
        Assert.Equal(["BEGIN"], source.Sent[0].Take(1));
        AssertText("chain", chain, ["Z9q-0", "Z9q-1", "7777001", "7777.5", "2099"], Identifiers(shop));
        Assert.Contains(source.Parameters[0], written => written.Value is "Z9q-0");
        Assert.Contains(source.Parameters[0], written => written.Value is 7_777_001);
    }

    // Gate 9 for concurrency tokens: a save compares each token with a placeholder, whose parameter is the value the entry
    // was read with, and writes a token's new value through a placeholder too.
    [Fact]
    public async Task Token_values_are_parameters()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(1),
                new StatementResult(
                    1,
                    [
                        [7_777_009L],
                    ]
                )
            ),
            ScriptStep.Ok()
        );
        await using var bank = new Bank.BankContext(Scripted.Options<Bank.BankContext>(source));
        var account = new Bank.Account
        {
            Id = 7,
            Owner = "Ada",
            Balance = 10m,
            Version = 7_777_001,
        };
        var document = new Bank.Document
        {
            Id = 1,
            Title = "a",
            Version = 7_777_003,
            Tag = "Z9q-0",
        };
        bank.Attach(account);
        bank.Attach(document);
        account.Balance = 12m;
        account.Version = 7_777_002;
        document.Title = "b";
        document.Tag = "Z9q-1";

        Assert.Equal(2, await bank.SaveChangesAsync(TestContext.Current.CancellationToken));

        string[] statements = [.. source.Sent.SelectMany(trip => trip)];
        Assert.Contains(
            "UPDATE \"Accounts\" SET \"Balance\" = $1, \"Version\" = $2 WHERE \"Id\" = $3 AND \"Version\" = $4",
            statements
        );
        Assert.Contains(
            "UPDATE \"Documents\" SET \"Tag\" = $1, \"Title\" = $2 WHERE \"Id\" = $3 AND \"xmin\" = $4::text::xid"
                + " AND \"Tag\" IS NOT DISTINCT FROM $5 RETURNING \"xmin\"::text::bigint",
            statements
        );
        HashSet<string> known = Identifiers(bank);
        foreach (string statement in statements)
            AssertText("tokens", statement, ["7777001", "7777002", "7777003", "Z9q-0", "Z9q-1"], known);
        object?[] written = [.. source.Parameters.SelectMany(trip => trip).Select(parameter => parameter.Value)];
        Assert.Contains(7_777_001, written);
        Assert.Contains(7_777_002, written);
        Assert.Contains(7_777_003L, written);
        Assert.Contains("Z9q-0", written);
        Assert.Contains("Z9q-1", written);
        Assert.Equal(7_777_009u, document.Version);
    }

    private static void AssertText(string name, string sql, IEnumerable<string> sentinels, HashSet<string> known)
    {
        foreach (string sentinel in sentinels)
            Assert.False(sql.Contains(sentinel, StringComparison.Ordinal), $"{name}: the text holds the value {sentinel}: {sql}");

        string unquoted = QuotedIdentifier().Replace(sql, " ");
        foreach (Match literal in StringLiteral().Matches(unquoted))
            Assert.True(
                literal.Value is "''" or "'UTC'" or "'day'" or "'second'",
                $"{name}: the text holds the string literal {literal.Value}: {sql}"
            );
        foreach (Match number in NumberLiteral().Matches(StringLiteral().Replace(unquoted, " ")))
            Assert.True(number.Value is "0" or "1" or "2", $"{name}: the text holds the number {number.Value}: {sql}");

        foreach (Match identifier in QuotedIdentifier().Matches(sql))
        {
            string inner = identifier.Groups["name"].Value;
            Assert.True(
                known.Contains(inner) || ModuleAlias().IsMatch(inner),
                $"{name}: the text quotes {identifier.Value}, which is no model table, column or alias: {sql}"
            );
        }
    }

    // A3 for ExecuteSqlAsync and ExecuteSqlRawAsync: the text the server receives is the caller's, its holes placeholders.
    // The scripted writer records no arrays; an array hole reaches the writer through the same plan as a raw query's.
    [Fact]
    public async Task Execute_values_are_parameters()
    {
        string text = "Z9q-0";
        int number = 7_777_001;
        long points = 7_777_002L;
        decimal balance = 7777.5m;
        double score = 7778.5;
        DateTime created = new(2099, 7, 7, 0, 0, 0, DateTimeKind.Utc);
        Guid external = Guid.Parse("7a7a0000-0000-0000-0000-000000000006");
        Status level = (Status)77;
        bool active = true;
        string[] sentinels = ["Z9q-0", "7777001", "7777002", "7777.5", "7778.5", "2099", "7a7a0000", "77"];
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)), ScriptStep.Rows(new StatementResult(1)));
        await using var shop = new QueryShop(
            new DbContextOptionsBuilder<QueryShop>().UseProvider(new ScriptedProvider(source)).Options
        );

        await shop.Database.ExecuteSqlAsync(
            $"UPDATE \"Patrons\" SET \"Name\" = {text}, \"Age\" = {number}, \"Points\" = {points}, \"Balance\" = {balance}, \"Score\" = {score}, \"Created\" = {created} WHERE \"ExternalId\" = {external} AND \"Level\" = {level} AND \"IsActive\" = {active}",
            TestContext.Current.CancellationToken
        );
        await shop.Database.ExecuteSqlRawAsync(
            "UPDATE \"Patrons\" SET \"Name\" = {0}, \"Points\" = {1} WHERE \"Created\" < {2} AND \"Level\" = {3} AND \"Name\" <> {0}",
            [text, points, created, level],
            TestContext.Current.CancellationToken
        );

        Assert.Equal(
            [
                [
                    "UPDATE \"Patrons\" SET \"Name\" = $1, \"Age\" = $2, \"Points\" = $3, \"Balance\" = $4, \"Score\" = $5, \"Created\" = $6 WHERE \"ExternalId\" = $7 AND \"Level\" = $8 AND \"IsActive\" = $9",
                ],
                [
                    "UPDATE \"Patrons\" SET \"Name\" = $1, \"Points\" = $2 WHERE \"Created\" < $3 AND \"Level\" = $4 AND \"Name\" <> $1",
                ],
            ],
            source.Sent
        );
        foreach (string statement in source.Sent.SelectMany(trip => trip))
        {
            foreach (string sentinel in sentinels)
                Assert.False(
                    statement.Contains(sentinel, StringComparison.Ordinal),
                    $"the text holds the value {sentinel}: {statement}"
                );
        }
        Assert.Equal([9, 4], source.Parameters.Select(written => written.Count));
    }

    private static Rel.ShopContext Shop() => new(new DbContextOptionsBuilder<Rel.ShopContext>().UsePostgres(Offline).Options);

    private static Rel.BlogContext Blog() => new(new DbContextOptionsBuilder<Rel.BlogContext>().UsePostgres(Offline).Options);

    private static Rel.TreeContext Tree() => new(new DbContextOptionsBuilder<Rel.TreeContext>().UsePostgres(Offline).Options);

    private static HashSet<string> Identifiers(DbContext context)
    {
        HashSet<string> names = [];
        foreach (RuntimeEntityType entity in context.GetModel().EntityTypes)
        {
            names.Add(entity.Table);
            foreach (RuntimeProperty property in entity.Properties)
                names.Add(property.Column);
        }
        return names;
    }

    private static Substitution Substitute(Expression tree, TerminalOperator terminal, bool namedEnums)
    {
        ShapeKey key = ShapeKey.Capture(tree, terminal);
        Assert.True(key.TryMatch(tree, terminal, out object?[] values));
        var substitution = new Substitution(namedEnums);
        var replacements = new Dictionary<Expression, Expression>(ReferenceEqualityComparer.Instance);
        IReadOnlyList<ValueSlot> slots = ValueSlots.Find(tree);
        Assert.Equal(values.Length, slots.Count);
        foreach (ValueSlot slot in slots)
        {
            object? value = values[slot.Index];
            if (value is null)
                continue;
            Type type = slot.Type;
            // C# compares an enum through its integer: the sentinel is the operand's, an enum.
            if (
                slot.Subtree is UnaryExpression { NodeType: ExpressionType.Convert } widened
                && (Nullable.GetUnderlyingType(widened.Operand.Type) ?? widened.Operand.Type) is { IsEnum: true } enumType
                && value is not Enum
            )
            {
                value = Enum.ToObject(enumType, value);
                type = widened.Operand.Type;
            }
            // C# folds an enum member into an integer constant; under named enums it may be one only a name can write,
            // so it stays (its golden test pins its placeholder).
            if (namedEnums && slot.Subtree is ConstantExpression && value is int)
                continue;
            object? sentinel = substitution.For(type, value);
            if (ReferenceEquals(sentinel, value))
                continue;
            replacements[slot.Subtree] = slot.Subtree switch
            {
                _ when ParameterEvaluator.SpanOperand(slot.Subtree) is { } operand => ((MethodCallExpression)slot.Subtree).Update(
                    null,
                    [Expression.Constant(sentinel, operand.Type)]
                ),
                // A boxing conversion keeps its operand's type, which the translator reads.
                UnaryExpression { NodeType: ExpressionType.Convert } convert
                    when convert.Operand.Type.IsInstanceOfType(sentinel) => convert.Update(
                    Expression.Constant(sentinel, convert.Operand.Type)
                ),
                _ => Expression.Constant(sentinel, slot.Subtree.Type),
            };
        }
        substitution.Tree = new Replacer(replacements).Visit(tree)!;
        return substitution;
    }

    [GeneratedRegex("\"(?<name>[^\"]*)\"")]
    private static partial Regex QuotedIdentifier();

    // A C# string literal on one line, regular or verbatim, interpolated or not.
    [GeneratedRegex(@"\$?@?""(?:[^""\\\n]|\\.|"""")*""")]
    private static partial Regex CSharpString();

    [GeneratedRegex(@"\bepic \d+", RegexOptions.IgnoreCase)]
    private static partial Regex EpicName();

    [GeneratedRegex("'(?:[^']|'')*'")]
    private static partial Regex StringLiteral();

    // A number not part of a word or a placeholder ($1).
    [GeneratedRegex(@"(?<![\w$.])\d+(?:\.\d+)?(?![\w.])")]
    private static partial Regex NumberLiteral();

    // Table and column aliases, the row number of a filtered include, and the names of a keyed bulk statement: its
    // target, its derived table and that table's key and value columns.
    [GeneratedRegex("^(?:[tckv][0-9]+|rn|u|s)$")]
    private static partial Regex ModuleAlias();

    private sealed class Replacer(Dictionary<Expression, Expression> replacements) : ExpressionVisitor
    {
        public override Expression? Visit(Expression? node) =>
            node is not null && replacements.TryGetValue(node, out Expression? replacement) ? replacement : base.Visit(node);

        // A query root returns itself from VisitChildren, so a raw root's holes are rebuilt here.
        protected override Expression VisitExtension(Expression node) =>
            node is RawQueryRootExpression raw
                ? raw.WithHoles([.. raw.Holes.Select(hole => Visit(hole)!)])
                : base.VisitExtension(node);
    }

    // The sentinels of one case, numbered in slot order, and the strings the text must not hold.
    private sealed class Substitution(bool namedEnums)
    {
        private int next;

        public Expression Tree { get; set; } = Expression.Empty();

        public List<string> Sentinels { get; } = [];

        public int Booleans { get; private set; }

        public object? For(Type type, object value)
        {
            if (value is bool)
            {
                Booleans++;
                return value;
            }
            // A captured set is a source of the query, not a value of the application.
            if (value is IQueryable)
                return value;
            if (value is not string && value is IEnumerable elements)
                return Collection(type, elements);
            return Scalar(Nullable.GetUnderlyingType(type) ?? type, value);
        }

        private object Collection(Type type, IEnumerable elements)
        {
            Type element = type.IsArray ? type.GetElementType()! : type.GetGenericArguments()[0];
            object?[] items = [.. elements.Cast<object?>().Select(item => item is null ? null : For(element, item))];
            Array array = Array.CreateInstance(element, items.Length);
            for (int i = 0; i < items.Length; i++)
                array.SetValue(items[i], i);
            if (type.IsAssignableFrom(array.GetType()))
                return array;
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
            {
                MethodInfo create = typeof(ImmutableArray)
                    .GetMethods()
                    .Single(method =>
                        method.Name == nameof(ImmutableArray.CreateRange)
                        && method.GetParameters() is [{ ParameterType: { IsGenericType: true } sequence }]
                        && sequence.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                    )
                    .MakeGenericMethod(element);
                return create.Invoke(null, [array])!;
            }
            return Activator.CreateInstance(type, array)!;
        }

        private object Scalar(Type type, object value)
        {
            int n = next++;
            object sentinel;
            string text;
            switch (value)
            {
                case string:
                    sentinel = text = $"Z9q-{n}";
                    break;
                case int:
                    sentinel = 7_777_001 + n;
                    text = sentinel.ToString()!;
                    break;
                case long:
                    sentinel = 7_777_001L + n;
                    text = sentinel.ToString()!;
                    break;
                case short:
                    sentinel = (short)(7_001 + n);
                    text = sentinel.ToString()!;
                    break;
                case decimal:
                    sentinel = 7777.5m + n;
                    text = ((decimal)sentinel).ToString(CultureInfo.InvariantCulture);
                    break;
                case double:
                    sentinel = 7777.5 + n;
                    text = ((double)sentinel).ToString(CultureInfo.InvariantCulture);
                    break;
                case float:
                    sentinel = 7777.5f + n;
                    text = ((float)sentinel).ToString(CultureInfo.InvariantCulture);
                    break;
                case Guid:
                    sentinel = Guid.Parse($"7a7a0000-0000-0000-0000-{n:D12}");
                    text = sentinel.ToString()!;
                    break;
                case DateTime original:
                    sentinel = DateTime.SpecifyKind(new DateTime(2099, 7, 7).AddDays(n), original.Kind);
                    text = "2099";
                    break;
                case DateTimeOffset original:
                    sentinel = new DateTimeOffset(2099, 7, 7, 0, 0, 0, original.Offset).AddDays(n);
                    text = "2099";
                    break;
                case Enum when namedEnums:
                    Array members = Enum.GetValuesAsUnderlyingType(value.GetType());
                    sentinel = Enum.ToObject(value.GetType(), members.GetValue(members.Length - 1)!);
                    text = Enum.GetName(value.GetType(), sentinel)!;
                    break;
                case Enum:
                    sentinel = Enum.ToObject(value.GetType(), 70 + n);
                    text = (70 + n).ToString(CultureInfo.InvariantCulture);
                    break;
                // An entity compared by its key (spec §3.10): a new entity whose key is the sentinel.
                case Led.Customer:
                    sentinel = new Led.Customer { Id = 7_777_001 + n };
                    text = (7_777_001 + n).ToString(CultureInfo.InvariantCulture);
                    break;
                case Led.Order:
                    sentinel = new Led.Order { Id = 7_777_001 + n };
                    text = (7_777_001 + n).ToString(CultureInfo.InvariantCulture);
                    break;
                default:
                    throw new InvalidOperationException($"No sentinel for a value of type {type.Name}.");
            }
            Sentinels.Add(text);
            return sentinel;
        }
    }
}
