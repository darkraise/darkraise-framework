using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Darkraise.Data.Metadata;
using Darkraise.Data.Metadata.Builders;
using Darkraise.Data.Sql;

namespace Darkraise.Data;

/// <summary>
/// The relationship stage of the model build (spec §3.2 steps 1 to 8): pairs navigations, finds or declares foreign keys,
/// and settles each relationship's kind, requiredness, delete behaviour, index and constraint name; fluent configuration
/// beats annotation beats convention, per facet.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class RelationshipConventions
{
    // One relationship while it is built: its two ends, and every fluent chain that configured it.
    private sealed class Edge(RuntimeEntityType first, RuntimeNavigation? firstNavigation, RuntimeEntityType second)
    {
        public RuntimeEntityType First { get; } = first;

        public RuntimeNavigation? FirstNavigation { get; } = firstNavigation;

        public RuntimeEntityType Second { get; } = second;

        public RuntimeNavigation? SecondNavigation { get; set; }

        // Null until the kind is settled; for one-to-one, until the dependent is.
        public bool? FirstIsDependent { get; set; }

        public bool OneToOne { get; set; }

        public bool ManyToMany { get; set; }

        public List<RelationshipConfiguration> Fluent { get; } = [];

        public T? Facet<T>(Func<RelationshipConfiguration, T?> facet)
            where T : class
        {
            T? value = null;
            foreach (RelationshipConfiguration configured in Fluent)
                value = facet(configured) ?? value;
            return value;
        }

        public T? ValueFacet<T>(Func<RelationshipConfiguration, T?> facet)
            where T : struct
        {
            T? value = null;
            foreach (RelationshipConfiguration configured in Fluent)
                value = facet(configured) ?? value;
            return value;
        }
    }

    private readonly Dictionary<Type, RuntimeEntityType> byType;
    private readonly IReadOnlyDictionary<Type, EntityConfiguration> configurations;
    private readonly IReadOnlyDictionary<Type, IReadOnlyList<ScannedProperty>> scanned;
    private readonly ModelBuildFailures failures;
    private readonly StoreTypeMapping mapping;
    private readonly Dictionary<RuntimeNavigation, Edge> edgeOf = [];
    private readonly List<Edge> edges = [];
    private readonly Dictionary<RuntimeEntityType, List<RuntimeProperty>> shadows = [];
    private readonly Dictionary<(RuntimeEntityType, string), Edge> fixedShadows = [];

    private RelationshipConventions(
        IReadOnlyList<RuntimeEntityType> built,
        IReadOnlyDictionary<Type, EntityConfiguration> configurations,
        IReadOnlyDictionary<Type, IReadOnlyList<ScannedProperty>> scanned,
        ModelBuildFailures failures,
        StoreTypeMapping mapping
    )
    {
        byType = built.ToDictionary(entity => entity.ClrType);
        this.configurations = configurations;
        this.scanned = scanned;
        this.failures = failures;
        this.mapping = mapping;
    }

    /// <summary>
    /// Builds the relationships of <paramref name="built"/>, adding a failure for each one that cannot be, and adds each
    /// implicit many-to-many join type to <paramref name="built"/>.
    /// </summary>
    public static void Apply(
        List<RuntimeEntityType> built,
        IReadOnlyDictionary<Type, EntityConfiguration> configurations,
        IReadOnlyDictionary<Type, IReadOnlyList<ScannedProperty>> scanned,
        ModelBuildFailures failures,
        StoreTypeMapping mapping
    ) => new RelationshipConventions(built, configurations, scanned, failures, mapping).Run(built);

    private void Run(List<RuntimeEntityType> built)
    {
        List<RuntimeNavigation> navigations = [];
        foreach (RuntimeEntityType entity in built)
        foreach (RuntimeNavigation navigation in entity.Navigations)
        {
            if (entity.IsKeyless || navigation.TargetType.IsKeyless)
            {
                failures.Add(
                    entity.ClrType,
                    navigation.Name,
                    entity.IsKeyless
                        ? "the entity type is keyless, so it cannot have a navigation."
                        : $"the navigation leads to the keyless entity type {navigation.TargetType.DisplayName}.",
                    "mark the navigation [NotMapped], or give both entity types a key."
                );
                continue;
            }
            navigations.Add(navigation);
        }
        HashSet<RuntimeNavigation> usable = [.. navigations];

        foreach (RuntimeEntityType entity in built)
            if (configurations.TryGetValue(entity.ClrType, out EntityConfiguration? configuration))
                foreach (RelationshipConfiguration relationship in configuration.Relationships)
                    Fluent(entity, relationship, usable);

        foreach (RuntimeNavigation navigation in navigations)
            if (
                !edgeOf.ContainsKey(navigation)
                && Property(navigation).GetCustomAttribute<InversePropertyAttribute>() is { } inverse
            )
                Annotated(navigation, inverse.Property, usable);

        foreach (
            IGrouping<(RuntimeEntityType, RuntimeEntityType), RuntimeNavigation> group in navigations
                .Where(navigation => !edgeOf.ContainsKey(navigation))
                .GroupBy(navigation => Ends(navigation))
        )
            PairByConvention(group.Key.Item1, group.Key.Item2, [.. group]);

        foreach (Edge edge in edges)
            if (!edge.ManyToMany)
                Build(edge);

        // Join types come last: an explicit join entity's foreign keys are the ones the steps above built.
        Dictionary<string, RuntimeEntityType> names = built.ToDictionary(entity => entity.Name, StringComparer.Ordinal);
        Dictionary<(string?, string), RuntimeEntityType> tables = [];
        foreach (RuntimeEntityType entity in built)
            if (entity.HasTable)
                tables.TryAdd((entity.Schema, entity.Table), entity);
        foreach (Edge edge in edges)
            if (edge.ManyToMany)
                ManyToMany(edge, built, names, tables);

        foreach (RuntimeEntityType entity in built)
        {
            entity.ForeignKeys = [.. entity.ForeignKeys.OrderBy(key => key.ConstraintName, StringComparer.Ordinal)];
            entity.ReferencingForeignKeys =
            [
                .. entity.ReferencingForeignKeys.OrderBy(key => key.ConstraintName, StringComparer.Ordinal),
            ];
        }
    }

    // Step 1 through the fluent API: HasOne/HasMany chains, two chains over one navigation configuring one relationship.
    private void Fluent(RuntimeEntityType declaring, RelationshipConfiguration relationship, HashSet<RuntimeNavigation> usable)
    {
        if (!byType.TryGetValue(relationship.InverseType, out RuntimeEntityType? target))
            return;
        RuntimeNavigation? navigation = null;
        if (
            relationship.NavigationName is { } name
            && (navigation = Named(declaring, name, relationship.IsCollection ? "HasMany" : "HasOne")) is null
        )
            return;
        RuntimeNavigation? inverse = null;
        if (relationship.InverseName is { } inverseName)
        {
            string call = relationship.Many == true ? "WithMany" : "WithOne";
            if ((inverse = Named(target, inverseName, call)) is null)
                return;
        }
        if ((navigation is not null && !usable.Contains(navigation)) || (inverse is not null && !usable.Contains(inverse)))
            return;

        Edge? edge =
            (navigation is not null ? edgeOf.GetValueOrDefault(navigation) : null)
            ?? (inverse is not null ? edgeOf.GetValueOrDefault(inverse) : null);
        if (edge is null)
        {
            edge = new Edge(declaring, navigation, target) { SecondNavigation = inverse };
            bool collection = relationship.IsCollection;
            bool? many = relationship.Many ?? (inverse is null ? null : inverse.IsCollection);
            if (collection && many == true)
                edge.ManyToMany = true;
            else if (!collection && many == false)
                edge.OneToOne = true;
            else
                edge.FirstIsDependent = !collection;
            Add(edge);
        }
        edge.Fluent.Add(relationship);
    }

    // Step 1 through [InverseProperty] on either navigation.
    private void Annotated(RuntimeNavigation navigation, string inverseName, HashSet<RuntimeNavigation> usable)
    {
        RuntimeNavigation? inverse = Named(navigation.TargetType, inverseName, "[InverseProperty]");
        if (inverse is null || edgeOf.ContainsKey(inverse) || !usable.Contains(inverse))
            return;
        Add(Paired(navigation, inverse));
    }

    // Step 1 by convention: a navigation pairs with the only candidate the other side has, a type with itself included.
    private void PairByConvention(RuntimeEntityType a, RuntimeEntityType b, List<RuntimeNavigation> candidates)
    {
        if (a == b)
        {
            if (candidates.Count == 1)
                Add(Lone(candidates[0]));
            else if (candidates.Count == 2 && candidates[0].IsCollection != candidates[1].IsCollection)
                Add(Paired(candidates[0], candidates[1]));
            else
                Ambiguous(a, candidates);
            return;
        }
        List<RuntimeNavigation> fromA = [.. candidates.Where(navigation => navigation.DeclaringType == a)];
        List<RuntimeNavigation> fromB = [.. candidates.Where(navigation => navigation.DeclaringType == b)];
        if (fromA.Count == 1 && fromB.Count == 1)
            Add(Paired(fromA[0], fromB[0]));
        else if (fromA.Count > 1 && fromB.Count > 0)
            Ambiguous(a, fromA);
        else if (fromB.Count > 1 && fromA.Count > 0)
            Ambiguous(b, fromB);
        else
            foreach (RuntimeNavigation navigation in candidates)
                Add(Lone(navigation));
    }

    private void Ambiguous(RuntimeEntityType declaring, List<RuntimeNavigation> candidates) =>
        failures.Add(
            declaring.ClrType,
            null,
            $"the navigations {string.Join(", ", candidates.Select(navigation => navigation.Name))} to {candidates[0].TargetType.DisplayName} cannot be paired with their inverses.",
            "[InverseProperty] or HasOne/HasMany, naming which navigations pair."
        );

    // Step 2: the kind, and for one-to-many which side is the dependent.
    private static Edge Paired(RuntimeNavigation first, RuntimeNavigation second)
    {
        Edge edge = new(first.DeclaringType, first, second.DeclaringType) { SecondNavigation = second };
        if (first.IsCollection && second.IsCollection)
            edge.ManyToMany = true;
        else if (!first.IsCollection && !second.IsCollection)
            edge.OneToOne = true;
        else
            edge.FirstIsDependent = !first.IsCollection;
        return edge;
    }

    private static Edge Lone(RuntimeNavigation navigation) =>
        new(navigation.DeclaringType, navigation, navigation.TargetType) { FirstIsDependent = !navigation.IsCollection };

    private void Add(Edge edge)
    {
        edges.Add(edge);
        if (edge.FirstNavigation is { } first)
            edgeOf[first] = edge;
        if (edge.SecondNavigation is { } second)
            edgeOf[second] = edge;
    }

    // Steps 3 to 8 for one relationship.
    private void Build(Edge edge)
    {
        bool? firstIsDependent = edge.OneToOne ? OneToOneDependent(edge) : edge.FirstIsDependent;
        if (firstIsDependent is not bool first)
            return;
        RuntimeEntityType dependent = first ? edge.First : edge.Second;
        RuntimeEntityType principal = first ? edge.Second : edge.First;
        RuntimeNavigation? toPrincipal = first ? edge.FirstNavigation : edge.SecondNavigation;
        RuntimeNavigation? toDependent = first ? edge.SecondNavigation : edge.FirstNavigation;
        if (dependent.IsKeyless || principal.Key is not { } key)
        {
            failures.Add(
                dependent.ClrType,
                toPrincipal?.Name,
                $"the relationship with {(dependent.IsKeyless ? principal : dependent).DisplayName} has a keyless end.",
                "give both entity types a key, or remove the relationship."
            );
            return;
        }

        (IReadOnlyList<RuntimeProperty>? properties, string origin) = ForeignKey(
            edge,
            dependent,
            principal,
            toPrincipal,
            toDependent
        );
        if (properties is null)
            return;

        if (properties.FirstOrDefault(property => property.IsRowVersion) is { } rowVersion)
        {
            failures.Add(dependent.ClrType, rowVersion.Name, ModelConventions.RowVersionInKey, "use another property there.");
            return;
        }

        if (
            properties.Count != key.Properties.Count
            || properties.Where((property, i) => !Matches(property, key.Properties[i])).Any()
        )
        {
            failures.Add(
                dependent.ClrType,
                toPrincipal?.Name,
                $"the foreign key ({Names(properties)}) does not match the key ({Names(key.Properties)}) of {principal.DisplayName}.",
                "name one foreign-key property per key property, each of the key property's type or its nullable form."
            );
            return;
        }

        bool clr = properties.All(property => !property.IsShadow);
        bool required =
            edge.ValueFacet(configured => configured.Required)
            ?? (
                toPrincipal is not null && Property(toPrincipal).GetCustomAttribute<RequiredAttribute>() is not null ? true
                : clr ? properties.All(property => !property.IsNullable)
                : toPrincipal is not null && Scanned(toPrincipal).Nullability == NullabilityState.NotNull
            );
        DeleteBehavior delete =
            edge.ValueFacet(configured => configured.DeleteBehavior)
            ?? (required ? DeleteBehavior.Cascade : DeleteBehavior.ClientSetNull);
        if (required && delete == DeleteBehavior.SetNull)
        {
            failures.Add(
                dependent.ClrType,
                toPrincipal?.Name,
                $"OnDelete(SetNull) is set on the required relationship to {principal.DisplayName}.",
                "make the relationship optional, or choose another delete behaviour."
            );
            return;
        }
        if (
            !required
            && properties.FirstOrDefault(property =>
                !property.IsShadow && property.ClrType.IsValueType && Nullable.GetUnderlyingType(property.ClrType) is null
            )
                is { } held
        )
        {
            failures.Add(
                dependent.ClrType,
                toPrincipal?.Name,
                $"IsRequired(false) is set on the relationship to {principal.DisplayName}, but the foreign key {held.Name} of type {held.ClrType.Name} cannot hold null.",
                "remove IsRequired(false), or make the foreign-key property's type nullable."
            );
            return;
        }
        foreach (RuntimeProperty property in properties)
            property.IsNullable = !required;

        NotGenerated(dependent, properties);
        AddIndex(dependent, properties, edge.OneToOne);

        string constraint =
            edge.Facet(configured => configured.ConstraintName)
            ?? IdentifierNames.Shorten(
                "FK_"
                    + dependent.Table
                    + "_"
                    + principal.Table
                    + "_"
                    + string.Join("_", properties.Select(property => property.Column)),
                mapping.MaxIdentifierLength,
                mapping.IdentifiersCountCharacters
            );
        RuntimeForeignKey foreignKey = new(
            dependent,
            principal,
            properties,
            key,
            required,
            edge.OneToOne,
            delete,
            constraint,
            origin
        )
        {
            DependentToPrincipal = toPrincipal,
            PrincipalToDependent = toDependent,
        };
        dependent.ForeignKeys = [.. dependent.ForeignKeys, foreignKey];
        principal.ReferencingForeignKeys = [.. principal.ReferencingForeignKeys, foreignKey];
        if (toPrincipal is not null)
        {
            toPrincipal.ForeignKey = foreignKey;
            toPrincipal.Inverse = toDependent;
        }
        if (toDependent is not null)
        {
            toDependent.ForeignKey = foreignKey;
            toDependent.Inverse = toPrincipal;
        }
    }

    // §3.3: the join type, implicit or UsingEntity<TJoin>, and the two skip navigations over it. The left side is the one
    // whose name sorts first (the side that started the edge, for a type with itself); the join's key leads with it.
    private void ManyToMany(
        Edge edge,
        List<RuntimeEntityType> built,
        Dictionary<string, RuntimeEntityType> names,
        Dictionary<(string?, string), RuntimeEntityType> tables
    )
    {
        bool firstIsLeft = string.CompareOrdinal(edge.First.DisplayName, edge.Second.DisplayName) <= 0;
        RuntimeEntityType left = firstIsLeft ? edge.First : edge.Second;
        RuntimeEntityType right = firstIsLeft ? edge.Second : edge.First;
        RuntimeNavigation? fromLeft = firstIsLeft ? edge.FirstNavigation : edge.SecondNavigation;
        RuntimeNavigation? fromRight = firstIsLeft ? edge.SecondNavigation : edge.FirstNavigation;
        if (left.Key is null || right.Key is null)
            return;

        RuntimeEntityType join;
        RuntimeForeignKey? toLeft;
        RuntimeForeignKey? toRight;
        if (edge.Facet(configured => configured.JoinEntityType) is { } joinType)
        {
            if (!byType.TryGetValue(joinType, out RuntimeEntityType? explicitJoin))
                return;
            join = explicitJoin;
            if ((toLeft = JoinForeignKey(join, left, right, left, null)) is null)
                return;
            if ((toRight = JoinForeignKey(join, left, right, right, toLeft)) is null)
                return;
        }
        else
        {
            string name = edge.Facet(configured => configured.JoinEntityName) ?? left.DisplayName + right.DisplayName;
            RuntimeEntityType? other = names.GetValueOrDefault(name) ?? tables.GetValueOrDefault((null, name));
            if (other is not null)
            {
                failures.Add(
                    left.ClrType,
                    fromLeft?.Name,
                    $"the join entity {name} of the many-to-many relationship with {right.DisplayName} maps the table {name}, which {other.DisplayName} also maps.",
                    "UsingEntity(\"Name\") on one of the relationships, giving its join entity its own name and table."
                );
                return;
            }
            List<RuntimeProperty> properties = [];
            List<RuntimeProperty> leftProperties = JoinProperties(properties, left, fromRight);
            List<RuntimeProperty> rightProperties = JoinProperties(properties, right, fromLeft);
            RuntimeKey key = new(
                IdentifierNames.Shorten("PK_" + name, mapping.MaxIdentifierLength, mapping.IdentifiersCountCharacters),
                properties
            );
            join = new RuntimeEntityType<JoinRow>(
                name,
                null,
                properties,
                key,
                [],
                [
                    .. properties.Select(property =>
                        (ColumnBinder<JoinRow>)ColumnBinders.JoinRow(name, property, properties.Count)
                    ),
                ],
                name: name
            );
            toLeft = JoinForeignKey(join, left, leftProperties);
            toRight = JoinForeignKey(join, right, rightProperties);
            built.Add(join);
            names.Add(name, join);
            tables.Add((null, name), join);
        }

        RuntimeSkipNavigation? leftSkip = fromLeft is null ? null : Skip(fromLeft, join, toLeft, toRight);
        RuntimeSkipNavigation? rightSkip = fromRight is null ? null : Skip(fromRight, join, toRight, toLeft);
        if (leftSkip is not null && rightSkip is not null)
        {
            leftSkip.Inverse = rightSkip;
            rightSkip.Inverse = leftSkip;
        }
    }

    // One join property per key property of side, named after the navigation that leads to side (else side's name).
    private static List<RuntimeProperty> JoinProperties(
        List<RuntimeProperty> properties,
        RuntimeEntityType side,
        RuntimeNavigation? toSide
    )
    {
        List<RuntimeProperty> added = [];
        foreach (RuntimeProperty keyProperty in side.RequiredKey.Properties)
        {
            string name = (toSide?.Name ?? side.DisplayName) + keyProperty.Name;
            string candidate = name;
            for (int suffix = 1; properties.Any(property => property.Name == candidate); suffix++)
                candidate = name + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
            RuntimeProperty property = new(
                candidate,
                properties.Count,
                keyProperty.ClrType,
                candidate,
                keyProperty.StoreType,
                keyProperty.Kind,
                false,
                keyProperty.MaxLength,
                keyProperty.EnumAsString,
                ValueGeneration.Never,
                null
            );
            properties.Add(property);
            added.Add(property);
        }
        return added;
    }

    // An implicit join type's required, cascading foreign key to one side, indexed unless it leads the key.
    private RuntimeForeignKey JoinForeignKey(
        RuntimeEntityType join,
        RuntimeEntityType principal,
        List<RuntimeProperty> properties
    )
    {
        AddIndex(join, properties, false);
        string constraint = IdentifierNames.Shorten(
            "FK_" + join.Table + "_" + principal.Table + "_" + string.Join("_", properties.Select(property => property.Column)),
            mapping.MaxIdentifierLength,
            mapping.IdentifiersCountCharacters
        );
        RuntimeForeignKey foreignKey = new(
            join,
            principal,
            properties,
            principal.RequiredKey,
            true,
            false,
            DeleteBehavior.Cascade,
            constraint,
            "many-to-many"
        );
        join.ForeignKeys = [.. join.ForeignKeys, foreignKey];
        principal.ReferencingForeignKeys = [.. principal.ReferencingForeignKeys, foreignKey];
        return foreignKey;
    }

    // UsingEntity<TJoin>: the one foreign key of TJoin to side, configured or found by the convention's name forms.
    private RuntimeForeignKey? JoinForeignKey(
        RuntimeEntityType join,
        RuntimeEntityType left,
        RuntimeEntityType right,
        RuntimeEntityType side,
        RuntimeForeignKey? taken
    )
    {
        RuntimeForeignKey[] found = [.. join.ForeignKeys.Where(key => key.Principal == side && key != taken)];
        if (found.Length == 0 && taken?.Principal != side && Conventional(join, side, null) is not null)
        {
            int before = failures.Count;
            Build(new Edge(join, null, side) { FirstIsDependent = true });
            if (failures.Count > before)
                return null;
            found = [.. join.ForeignKeys.Where(key => key.Principal == side && key != taken)];
        }
        if (found.Length == 1)
            return found[0];
        failures.Add(
            join.ClrType,
            null,
            $"UsingEntity<{join.DisplayName}>() joins {left.DisplayName} and {right.DisplayName}, but {join.DisplayName} has {found.Length} foreign keys to {side.DisplayName}, and a join entity needs exactly one to each side.",
            $"give {join.DisplayName} one foreign key to {side.DisplayName}: properties named {side.DisplayName} and the key's property names, or HasOne<{side.DisplayName}>() with HasForeignKey on it."
        );
        return null;
    }

    // Moves a collection navigation of a many-to-many relationship from the navigations to the skip navigations.
    private static RuntimeSkipNavigation Skip(
        RuntimeNavigation navigation,
        RuntimeEntityType join,
        RuntimeForeignKey foreignKey,
        RuntimeForeignKey inverseForeignKey
    )
    {
        RuntimeEntityType declaring = navigation.DeclaringType;
        RuntimeSkipNavigation skip = new(
            navigation.Name,
            declaring,
            navigation.TargetType,
            join,
            foreignKey,
            inverseForeignKey,
            (CollectionAccessor)navigation.Accessor
        );
        declaring.Navigations = [.. declaring.Navigations.Where(other => other != navigation)];
        declaring.SkipNavigations =
        [
            .. declaring.SkipNavigations.Append(skip).OrderBy(other => other.Name, StringComparer.Ordinal),
        ];
        return skip;
    }

    // Step 4: the side HasForeignKey<TDependent> or [ForeignKey] names, else the one side with a conventional foreign key.
    private bool? OneToOneDependent(Edge edge)
    {
        if (edge.Facet(configured => configured.DependentType) is { } named)
            return named == edge.First.ClrType;
        bool firstAnnotated = edge.FirstNavigation is { } a && Annotated(edge.First, a);
        bool secondAnnotated = edge.SecondNavigation is { } b && Annotated(edge.Second, b);
        if (firstAnnotated != secondAnnotated)
            return firstAnnotated;
        bool firstMatches = !firstAnnotated && Conventional(edge.First, edge.Second, edge.FirstNavigation) is not null;
        bool secondMatches = !secondAnnotated && Conventional(edge.Second, edge.First, edge.SecondNavigation) is not null;
        if (firstMatches != secondMatches)
            return firstMatches;
        failures.Add(
            edge.First.ClrType,
            edge.FirstNavigation?.Name,
            $"the one-to-one relationship with {edge.Second.DisplayName} has no side that is clearly the dependent.",
            "HasForeignKey<TDependent> naming the dependent side, or [ForeignKey] on it."
        );
        return null;
    }

    // Whether [ForeignKey] marks the dependent's navigation, or one of its properties naming that navigation.
    private bool Annotated(RuntimeEntityType declaring, RuntimeNavigation navigation) =>
        Property(navigation).GetCustomAttribute<ForeignKeyAttribute>() is not null
        || Scan(declaring)
            .Any(property =>
                property.Property.GetCustomAttribute<ForeignKeyAttribute>()?.Name is { } name
                && string.Equals(name, navigation.Name, StringComparison.Ordinal)
            );

    // Step 3: fluent names, else [ForeignKey], else the convention's name forms, else a shadow property.
    private (IReadOnlyList<RuntimeProperty>? Properties, string Origin) ForeignKey(
        Edge edge,
        RuntimeEntityType dependent,
        RuntimeEntityType principal,
        RuntimeNavigation? toPrincipal,
        RuntimeNavigation? toDependent
    )
    {
        if (edge.Facet(configured => configured.ForeignKeyNames) is { } fluent)
            return (Resolve(edge, dependent, principal, fluent, "HasForeignKey"), "HasForeignKey");

        IReadOnlyList<string>? annotated = null;
        foreach (RuntimeNavigation? navigation in new[] { toPrincipal, toDependent })
            if (navigation is not null && Property(navigation).GetCustomAttribute<ForeignKeyAttribute>() is { } attribute)
                annotated =
                [
                    .. attribute.Name.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
                ];
        if (annotated is null && toPrincipal is not null)
        {
            string[] marked =
            [
                .. Scan(dependent)
                    .Where(property =>
                        property.Property.GetCustomAttribute<ForeignKeyAttribute>()?.Name is { } name
                        && string.Equals(name, toPrincipal.Name, StringComparison.Ordinal)
                    )
                    .Select(property => property.Name),
            ];
            if (marked.Length > 0)
                annotated = marked;
        }
        if (annotated is not null)
            return (Resolve(edge, dependent, principal, annotated, "[ForeignKey]"), "[ForeignKey]");

        if (Conventional(dependent, principal, toPrincipal) is { } found)
            return (found, "convention");

        RuntimeKey key = principal.RequiredKey;
        string prefix = toPrincipal?.Name ?? principal.DisplayName;
        List<RuntimeProperty> declared = [];
        foreach (RuntimeProperty keyProperty in key.Properties)
            declared.Add(Shadow(dependent, Unique(dependent, prefix + keyProperty.Name), keyProperty));
        return (declared, "convention");
    }

    // The first of the four name forms all of whose names are mapped properties of the dependent.
    private static RuntimeProperty[]? Conventional(
        RuntimeEntityType dependent,
        RuntimeEntityType principal,
        RuntimeNavigation? toPrincipal
    )
    {
        if (principal.Key is not { } key)
            return null;
        List<string[]> forms = [];
        if (toPrincipal is not null)
        {
            forms.Add([.. key.Properties.Select(property => toPrincipal.Name + property.Name)]);
            if (key.Properties.Count == 1)
                forms.Add([toPrincipal.Name + "Id"]);
        }
        forms.Add([.. key.Properties.Select(property => principal.DisplayName + property.Name)]);
        if (key.Properties.Count == 1)
            forms.Add([principal.DisplayName + "Id"]);
        foreach (string[] form in forms)
        {
            RuntimeProperty[] found =
            [
                .. form.Select(name => Mapped(dependent, name, StringComparison.OrdinalIgnoreCase)).OfType<RuntimeProperty>(),
            ];
            if (found.Length == form.Length)
                return found;
        }
        return null;
    }

    // Names from HasForeignKey or [ForeignKey]: a mapped property, else (for a name the type has no property of) a shadow.
    private List<RuntimeProperty>? Resolve(
        Edge edge,
        RuntimeEntityType dependent,
        RuntimeEntityType principal,
        IReadOnlyList<string> names,
        string source
    )
    {
        RuntimeKey key = principal.RequiredKey;
        List<RuntimeProperty> properties = [];
        for (int i = 0; i < names.Count; i++)
        {
            string name = names[i];
            if (Mapped(dependent, name, StringComparison.Ordinal) is { } mapped)
            {
                properties.Add(mapped);
                continue;
            }
            if (source != "HasForeignKey" || Scan(dependent).Any(property => property.Name == name) || i >= key.Properties.Count)
            {
                failures.Add(
                    dependent.ClrType,
                    null,
                    $"{source} names {name}, which is not a mapped property of {dependent.DisplayName}.",
                    "name a mapped property, or a name the type has no property of for a shadow foreign key."
                );
                return null;
            }
            if (fixedShadows.TryGetValue((dependent, name), out Edge? other) && other != edge)
            {
                failures.Add(
                    dependent.ClrType,
                    null,
                    $"two relationships name the shadow foreign key {name}.",
                    "give each relationship its own foreign-key name."
                );
                return null;
            }
            fixedShadows[(dependent, name)] = edge;
            properties.Add(
                shadows.GetValueOrDefault(dependent)?.FirstOrDefault(shadow => shadow.Name == name)
                    ?? Shadow(dependent, name, key.Properties[i])
            );
        }
        return properties;
    }

    private RuntimeProperty Shadow(RuntimeEntityType dependent, string name, RuntimeProperty keyProperty)
    {
        PropertyConfiguration? configured = configurations.GetValueOrDefault(dependent.ClrType)?.FindProperty(name);
        RuntimeProperty shadow = new(
            name,
            -1,
            configured?.DeclaredType ?? keyProperty.ClrType,
            configured?.Column ?? name,
            configured?.StoreType ?? keyProperty.StoreType,
            keyProperty.Kind,
            true,
            keyProperty.MaxLength,
            keyProperty.EnumAsString,
            ValueGeneration.Never,
            null,
            isShadow: true
        );
        if (!shadows.TryGetValue(dependent, out List<RuntimeProperty>? declared))
            shadows[dependent] = declared = [];
        declared.Add(shadow);
        return shadow;
    }

    // A shadow name the type does not use yet, suffixed 1, 2, … when it does.
    private string Unique(RuntimeEntityType dependent, string name)
    {
        string candidate = name;
        for (int suffix = 1; Taken(dependent, candidate); suffix++)
            candidate = name + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return candidate;
    }

    private bool Taken(RuntimeEntityType dependent, string name) =>
        Scan(dependent).Any(property => string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
        || shadows
            .GetValueOrDefault(dependent)
            ?.Any(shadow => string.Equals(shadow.Name, name, StringComparison.OrdinalIgnoreCase)) == true;

    // R3: a key property inside a foreign key is not generated by convention; a fluent or annotated generation stays.
    private void NotGenerated(RuntimeEntityType dependent, IReadOnlyList<RuntimeProperty> properties)
    {
        if (dependent.Key is not { } key)
            return;
        foreach (RuntimeProperty property in properties)
        {
            if (property.IsShadow || !key.Properties.Contains(property) || property.Generated == ValueGeneration.Never)
                continue;
            bool configured =
                configurations.GetValueOrDefault(dependent.ClrType)?.FindProperty(property.Name)?.Generated is not null;
            bool annotated =
                Scan(dependent)
                    .First(scanned => scanned.Name == property.Name)
                    .Property.GetCustomAttribute<DatabaseGeneratedAttribute>()
                is not null;
            if (!configured && !annotated)
                property.Generated = ValueGeneration.Never;
        }
    }

    // Step 7: an index unless the columns lead the primary key or another index.
    private void AddIndex(RuntimeEntityType dependent, IReadOnlyList<RuntimeProperty> properties, bool unique)
    {
        if (dependent.Key is { } key && Leads(properties, key.Properties))
            return;
        if (dependent.Indexes.Any(index => Leads(properties, index.Properties)))
            return;
        string name = IdentifierNames.Shorten(
            "IX_" + dependent.Table + "_" + string.Join("_", properties.Select(property => property.Column)),
            mapping.MaxIdentifierLength,
            mapping.IdentifiersCountCharacters
        );
        dependent.Indexes = [.. dependent.Indexes, new RuntimeIndex(name, properties, unique)];
    }

    private static bool Leads(IReadOnlyList<RuntimeProperty> properties, IReadOnlyList<RuntimeProperty> over) =>
        properties.Count <= over.Count && properties.Select((property, i) => over[i] == property).All(same => same);

    private static bool Matches(RuntimeProperty foreignKey, RuntimeProperty key) =>
        foreignKey.ClrType == key.ClrType || Nullable.GetUnderlyingType(foreignKey.ClrType) == key.ClrType;

    private RuntimeNavigation? Named(RuntimeEntityType declaring, string name, string call)
    {
        if (declaring.FindNavigation(name) is { } navigation)
            return navigation;
        failures.Add(
            declaring.ClrType,
            name,
            $"{call} names {name}, which is not a navigation of {declaring.DisplayName}.",
            "name a navigation: a public property of an entity type of the model, or a supported collection of one."
        );
        return null;
    }

    private static RuntimeProperty? Mapped(RuntimeEntityType entity, string name, StringComparison comparison) =>
        entity.Properties.FirstOrDefault(property => string.Equals(property.Name, name, comparison));

    private IReadOnlyList<ScannedProperty> Scan(RuntimeEntityType entity) => scanned[entity.ClrType];

    private ScannedProperty Scanned(RuntimeNavigation navigation) =>
        Scan(navigation.DeclaringType).First(property => property.Name == navigation.Name);

    private PropertyInfo Property(RuntimeNavigation navigation) => Scanned(navigation).Property;

    private static (RuntimeEntityType, RuntimeEntityType) Ends(RuntimeNavigation navigation) =>
        string.CompareOrdinal(navigation.DeclaringType.Name, navigation.TargetType.Name) <= 0
            ? (navigation.DeclaringType, navigation.TargetType)
            : (navigation.TargetType, navigation.DeclaringType);

    private static string Names(IReadOnlyList<RuntimeProperty> properties) =>
        string.Join(", ", properties.Select(property => property.Name));
}
