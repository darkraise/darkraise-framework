namespace Darkraise.Inference.Templates;

/// <summary>Walks through the statements of a template and writes its text.</summary>
internal sealed class TemplateRun(TemplateContext context)
{
    private enum Flow
    {
        Next,
        Break,
        Continue,
    }

    private const string SomeItem = "an item";

    private readonly TemplateBudget _budget = context.Budget;

    /// <summary>The line of the statement that runs, or that failed.</summary>
    internal int Line { get; private set; }

    internal MarkedText Render(IReadOnlyList<TemplateStatement> template, TemplateScope variables)
    {
        MarkedTextBuilder output = context.NewText();
        Run(template, variables, output);
        return output.Build();
    }

    private Flow Run(IReadOnlyList<TemplateStatement> body, TemplateScope scope, MarkedTextBuilder output)
    {
        _budget.Enter();
        int line = Line;
        Flow flow = Flow.Next;
        for (int i = 0; i < body.Count && flow == Flow.Next; i++)
        {
            _budget.Spend();
            Line = body[i].Line;
            flow = Run(body[i], scope, output);
        }

        Line = line;
        _budget.Leave();
        return flow;
    }

    private Flow Run(TemplateStatement statement, TemplateScope scope, MarkedTextBuilder output)
    {
        switch (statement)
        {
            case DataStatement data:
                output.Append(data.Text);
                return Flow.Next;
            case OutputStatement written:
                output.Append(TemplateValues.ToText(Evaluate(written.Value, scope)));
                return Flow.Next;
            case IfStatement choice:
                foreach (IfBranch branch in choice.Branches)
                {
                    if (IsTrue(branch.Condition, scope))
                        return Run(branch.Body, scope, output);
                }

                return Run(choice.Else, scope, output);
            case ForStatement loop:
                RunLoop(loop, scope, output);
                return Flow.Next;
            case SetStatement { Attribute: null } set:
                scope.Set(set.Name, Evaluate(set.Value, scope));
                return Flow.Next;
            case SetStatement { Attribute: { } attribute } set:
                if (!scope.TryGet(set.Name, out object? target) || target is not NamespaceValue space)
                    throw new TemplateFailure($"it sets an attribute of {TemplateLexer.Quote(set.Name)}, which is no namespace");
                space.Attributes.Set(MarkedText.FromTemplate(attribute), Evaluate(set.Value, scope));
                return Flow.Next;
            case SetBlockStatement block:
                MarkedTextBuilder text = context.NewText();
                Flow flow = Run(block.Body, new TemplateScope(scope), text);
                scope.Set(block.Name, text.Build());
                return flow;
            case MacroStatement macro:
                scope.Set(macro.Name, new MacroValue(macro, scope));
                return Flow.Next;
            case GenerationStatement generation:
                return Run(generation.Body, new TemplateScope(scope), output);
            case BreakStatement:
                return Flow.Break;
            case ContinueStatement:
                return Flow.Continue;
            default:
                throw new InvalidOperationException($"There is no way to run a {statement.GetType().Name}.");
        }
    }

    private void RunLoop(ForStatement loop, TemplateScope scope, MarkedTextBuilder output)
    {
        IReadOnlyList<object?> items = TemplateValues.GetElements(Evaluate(loop.Elements, scope), _budget);
        for (int i = 0; i < items.Count; i++)
        {
            _budget.Spend();
            // Each round has its own variables.
            TemplateScope round = new(scope);
            round.Set("loop", new LoopValue(items, i));
            if (loop.Targets.Count == 1)
                round.Set(loop.Targets[0], items[i]);
            else
            {
                IReadOnlyList<object?> parts = TemplateValues.GetElements(items[i], _budget);
                if (parts.Count != loop.Targets.Count)
                    throw new TemplateFailure($"it takes {parts.Count} values apart into {loop.Targets.Count}");
                for (int part = 0; part < parts.Count; part++)
                    round.Set(loop.Targets[part], parts[part]);
            }

            if (Run(loop.Body, round, output) == Flow.Break)
                return;
        }
    }

    private bool IsTrue(TemplateExpression condition, TemplateScope scope) => TemplateValues.IsTrue(Evaluate(condition, scope));

    private object? Evaluate(TemplateExpression expression, TemplateScope scope)
    {
        _budget.Spend();
        _budget.Enter();
        object? value = expression switch
        {
            LiteralExpression literal => literal.Value,
            NameExpression name => scope.TryGet(name.Name, out object? found) ? found
            : TemplateParser.IsGlobal(name.Name) ? FunctionValue.Instance
            : new UndefinedValue(name.Name),
            AttributeExpression member => GetAttribute(Evaluate(member.Target, scope), member.Name),
            ItemExpression item => GetItem(Evaluate(item.Target, scope), Evaluate(item.Key, scope)),
            SliceExpression slice => EvaluateSlice(slice, scope),
            NotExpression not => !IsTrue(not.Operand, scope),
            NegateExpression negation => Calculate(BinaryOperator.Subtract, 0L, Evaluate(negation.Operand, scope)),
            BinaryExpression binary => EvaluateBinary(binary, scope),
            ComparisonExpression comparison => EvaluateComparison(comparison, scope),
            ConditionalExpression conditional => IsTrue(conditional.Condition, scope) ? Evaluate(conditional.Then, scope)
            : conditional.Else is { } other ? Evaluate(other, scope)
            : new UndefinedValue("the inline if"),
            TestExpression test => test.Test(Evaluate(test.Operand, scope)),
            FunctionExpression call => EvaluateCall(call, scope),
            MacroCallExpression call => CallMacro(call, scope),
            ListExpression list => new ListValue([.. list.Items.Select(item => Evaluate(item, scope))]),
            MapExpression map => EvaluateMap(map, scope),
            NewMapExpression map => EvaluateNewMap(map, scope),
            _ => throw new InvalidOperationException($"There is no way to evaluate a {expression.GetType().Name}."),
        };
        _budget.Leave();
        return value;
    }

    private object? EvaluateBinary(BinaryExpression binary, TemplateScope scope)
    {
        object? left = Evaluate(binary.Left, scope);
        return binary.Operator switch
        {
            BinaryOperator.And => TemplateValues.IsTrue(left) ? Evaluate(binary.Right, scope) : left,
            BinaryOperator.Or => TemplateValues.IsTrue(left) ? left : Evaluate(binary.Right, scope),
            BinaryOperator.Join => context.Join(
                TemplateValues.ToText(left),
                TemplateValues.ToText(Evaluate(binary.Right, scope))
            ),
            _ => Calculate(binary.Operator, left, Evaluate(binary.Right, scope)),
        };
    }

    private object? Calculate(BinaryOperator operation, object? left, object? right)
    {
        if (operation == BinaryOperator.Add)
        {
            switch (left, right)
            {
                case (MarkedText a, MarkedText b):
                    return context.Join(a, b);
                case (ListValue a, ListValue b):
                    _budget.Spend(a.Items.Count + b.Items.Count);
                    return new ListValue([.. a.Items, .. b.Items]);
            }
        }

        if (!TemplateValues.TryGetNumber(left, out long x) || !TemplateValues.TryGetNumber(right, out long y))
            throw new TemplateFailure($"it calculates with {TemplateValues.Describe(left)} and {TemplateValues.Describe(right)}");
        try
        {
            if (operation != BinaryOperator.Modulo)
                return checked(operation == BinaryOperator.Add ? x + y : x - y);
            // The sign is that of the divisor, as in Python.
            long rest = y == -1 ? 0 : x % y;
            return rest != 0 && rest < 0 != y < 0 ? rest + y : rest;
        }
        catch (ArithmeticException)
        {
            throw new TemplateFailure("it divides by zero, or a number of it has more than 63 bits");
        }
    }

    private bool EvaluateComparison(ComparisonExpression comparison, TemplateScope scope)
    {
        object? left = Evaluate(comparison.First, scope);
        foreach ((ComparisonOperator operation, TemplateExpression operand) in comparison.Others)
        {
            object? right = Evaluate(operand, scope);
            bool holds = operation switch
            {
                ComparisonOperator.Equal => TemplateValues.AreEqual(left, right, _budget),
                ComparisonOperator.NotEqual => !TemplateValues.AreEqual(left, right, _budget),
                ComparisonOperator.In => TemplateValues.Contains(right, left, _budget),
                ComparisonOperator.NotIn => !TemplateValues.Contains(right, left, _budget),
                ComparisonOperator.Less => TemplateValues.Compare(left, right, _budget) < 0,
                ComparisonOperator.LessOrEqual => TemplateValues.Compare(left, right, _budget) <= 0,
                ComparisonOperator.Greater => TemplateValues.Compare(left, right, _budget) > 0,
                _ => TemplateValues.Compare(left, right, _budget) >= 0,
            };
            if (!holds)
                return false;
            left = right;
        }

        return true;
    }

    // In Python an attribute of a mapping is its method first, and its item only when there is none.
    private static object? GetAttribute(object? target, string name) =>
        target is MapValue && TemplateFunctions.IsMethodOfPython(target, name)
            ? FunctionValue.Instance
            : GetMember(target, name, name);

    /// <param name="target">What it is a part of.</param>
    /// <param name="name">Its name.</param>
    /// <param name="shown">What an error calls it, because the name can be the text of a message.</param>
    private static object? GetMember(object? target, string name, string shown)
    {
        object? value;
        return target switch
        {
            UndefinedValue => throw new TemplateFailure(
                $"it reads {TemplateLexer.Quote(shown)} of {TemplateValues.Describe(target)}"
            ),
            MapValue map when map.TryGet(name, out value) => value,
            NamespaceValue space when space.Attributes.TryGet(name, out value) => value,
            LoopValue loop => loop.Get(name, shown),
            _ => TemplateFunctions.IsMethodOfPython(target, name) ? FunctionValue.Instance : new UndefinedValue(shown),
        };
    }

    private object? GetItem(object? target, object? key)
    {
        if (key is MarkedText name)
        {
            _budget.SpendText(name.Text.Length);
            return GetMember(target, name.Text, name.HasMessageText ? SomeItem : name.Text);
        }

        UndefinedValue missing = new(SomeItem);
        if (target is UndefinedValue)
            throw new TemplateFailure($"it reads an item of {TemplateValues.Describe(target)}");
        if (!TemplateValues.TryGetNumber(key, out long number))
            return missing;
        switch (target)
        {
            case ListValue list:
                number = number < 0 ? number + list.Items.Count : number;
                return number >= 0 && number < list.Items.Count ? list.Items[(int)number] : missing;
            case MarkedText text:
                int count = TemplateValues.CountCharacters(text.Text, _budget);
                number = number < 0 ? number + count : number;
                return number >= 0 && number < count ? Cut(text, (int)number, (int)number + 1) : missing;
            default:
                return missing;
        }
    }

    private object? EvaluateSlice(SliceExpression slice, TemplateScope scope)
    {
        object? target = Evaluate(slice.Target, scope);
        long? start = EvaluateBound(slice.Start, scope);
        long? stop = EvaluateBound(slice.Stop, scope);
        long step = EvaluateBound(slice.Step, scope) ?? 1;
        if (step == 0)
            throw new TemplateFailure("it takes a slice with a step of zero");
        switch (target)
        {
            case UndefinedValue:
                throw new TemplateFailure($"it takes a slice of {TemplateValues.Describe(target)}");
            case ListValue list:
                return new ListValue(Take(list.Items));
            case MarkedText text when step == 1:
                int count = TemplateValues.CountCharacters(text.Text, _budget);
                (long first, long last) = GetBounds(count);
                return Cut(text, (int)first, (int)Math.Max(first, last));
            case MarkedText text:
                MarkedTextBuilder characters = context.NewText();
                foreach (object? character in Take(TemplateValues.GetElements(text, _budget)))
                    characters.Append((MarkedText)character!);
                return characters.Build();
            default:
                return new UndefinedValue("a slice");
        }

        List<object?> Take(IReadOnlyList<object?> items)
        {
            (long first, long last) = GetBounds(items.Count);
            List<object?> taken = [];
            for (Int128 i = first; step > 0 ? i < last : i > last; i += step)
            {
                _budget.Spend();
                taken.Add(items[(int)i]);
            }

            return taken;
        }

        // As in Python, a bound outside of the list is moved to its end.
        (long First, long Last) GetBounds(int count)
        {
            long low = step > 0 ? 0 : -1;
            long high = step > 0 ? count : count - 1;
            return (Place(start, step > 0 ? low : high), Place(stop, step > 0 ? high : low));

            long Place(long? bound, long missing) =>
                bound is { } given ? Math.Clamp(given < 0 ? given + count : given, low, high) : missing;
        }
    }

    private long? EvaluateBound(TemplateExpression? bound, TemplateScope scope)
    {
        object? value = bound is null ? null : Evaluate(bound, scope);
        if (value is null)
            return null;
        return TemplateValues.TryGetNumber(value, out long number)
            ? number
            : throw new TemplateFailure($"it takes a slice up to {TemplateValues.Describe(value)}");
    }

    private MarkedText Cut(MarkedText text, int first, int last)
    {
        int start = TemplateValues.FindCharacter(text.Text, first);
        return context.NewText().Append(text, start, TemplateValues.FindCharacter(text.Text, last) - start).Build();
    }

    private object? EvaluateCall(FunctionExpression call, TemplateScope scope)
    {
        object? target = call.Target is null ? null : Evaluate(call.Target, scope);
        object?[] given = new object?[call.Arguments.Count];
        for (int i = 0; i < given.Length; i++)
            given[i] = call.Arguments[i] is { } argument ? Evaluate(argument, scope) : call.Function.Parameters[i].Default;
        if (!call.IsForEach)
            return call.Function.Run(context, target, given);

        List<object?> mapped = [];
        foreach (object? item in TemplateValues.GetElements(target, _budget))
        {
            _budget.Spend();
            mapped.Add(call.Function.Run(context, item, given));
        }

        return new ListValue(mapped);
    }

    private MarkedText CallMacro(MacroCallExpression call, TemplateScope scope)
    {
        if (!scope.TryGet(call.Name, out object? value) || value is not MacroValue { Macro: var macro, Scope: var outer })
            throw new TemplateFailure($"it calls {TemplateLexer.Quote(call.Name)}, which is no macro here");
        if (call.Arguments.Count > macro.Parameters.Count)
            throw new TemplateFailure($"it gives {TemplateLexer.Quote(call.Name)} too many arguments");

        _budget.Spend(macro.Parameters.Count * (1L + call.NamedArguments.Count));
        TemplateScope variables = new(outer);
        HashSet<string> given = new(StringComparer.Ordinal);
        for (int i = 0; i < call.Arguments.Count; i++)
        {
            given.Add(macro.Parameters[i].Name);
            variables.Set(macro.Parameters[i].Name, Evaluate(call.Arguments[i], scope));
        }

        foreach (NamedArgument argument in call.NamedArguments)
        {
            if (macro.Parameters.All(parameter => parameter.Name != argument.Name) || !given.Add(argument.Name))
                throw new TemplateFailure(
                    $"it gives {TemplateLexer.Quote(call.Name)} an argument {TemplateLexer.Quote(argument.Name)} that it cannot take"
                );
            variables.Set(argument.Name, Evaluate(argument.Value, scope));
        }

        foreach (MacroParameter parameter in macro.Parameters.Where(parameter => !given.Contains(parameter.Name)))
            variables.Set(
                parameter.Name,
                parameter.Default is { } standard ? Evaluate(standard, variables) : new UndefinedValue(parameter.Name)
            );

        MarkedTextBuilder text = context.NewText();
        Run(macro.Body, variables, text);
        return text.Build();
    }

    private MapValue EvaluateMap(MapExpression expression, TemplateScope scope)
    {
        MapValue map = new();
        foreach ((TemplateExpression key, TemplateExpression value) in expression.Entries)
        {
            object? given = Evaluate(key, scope);
            MarkedText name =
                given as MarkedText
                ?? throw new TemplateFailure($"it makes {TemplateValues.Describe(given)} the key of a mapping");
            _budget.SpendText(name.Text.Length);
            map.Set(name, Evaluate(value, scope));
        }

        return map;
    }

    private object EvaluateNewMap(NewMapExpression expression, TemplateScope scope)
    {
        MapValue map = new();
        foreach (NamedArgument entry in expression.Entries)
            map.Set(MarkedText.FromTemplate(entry.Name), Evaluate(entry.Value, scope));
        return expression.IsNamespace ? new NamespaceValue(map) : map;
    }
}
