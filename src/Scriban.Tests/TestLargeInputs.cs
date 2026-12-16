// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license. See license.txt file in the project root for full license information.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Threading.Tasks;
using Scriban.Functions;
using Scriban.Parsing;
using Scriban.Runtime;
using Scriban.Syntax;

namespace Scriban.Tests;

[TestFixture]
public class TestLargeInputs
{
    [Test]
    public void OversizedCustomTokenAtNonzeroOffsetIsRejected()
    {
        var options = new LexerOptions
        {
            Mode = ScriptMode.ScriptOnly,
            TryMatchCustomToken = (string text, TextPosition position, out int length, out TokenType type) =>
            {
                type = TokenType.Custom;
                length = int.MaxValue;
                return position.Offset > 0;
            }
        };
        var error = Assert.Throws<InvalidOperationException>(() => new Lexer("1+x", options: options).ToList());
        StringAssert.Contains("out of range", error!.Message);
    }

    [Test]
    public void SlicesAtDifferentOffsetsRetrieveTheSameDictionaryEntry()
    {
        var map = new Dictionary<ScriptStringSlice, int> { [new ScriptStringSlice("key")] = 42 };
        Assert.AreEqual(42, map["prefix-key!".Slice(7, 3)]);
    }

    [Test]
    public void BinaryLiteralsPreserveWidthAndFraction()
    {
        object? Parse(string bits) => Template.Parse("{{ 0b" + bits + " }}").Evaluate(new TemplateContext());
        Assert.AreEqual(-1, Parse(new string('1', 32)));
        Assert.AreEqual(uint.MaxValue, Parse(new string('1', 32) + "u"));
        Assert.AreEqual(-1L, Parse(new string('1', 64)));
        Assert.AreEqual(new BigInteger(ulong.MaxValue), Parse(new string('1', 64) + "U"));
        Assert.AreEqual((BigInteger.One << 32767) + 1, Parse("1" + new string('0', 32766) + "1"));
        Assert.AreEqual(5.625f, Parse("1_01.1_01f"));
        Assert.AreEqual(5.625d, Parse("1_01.1_01d"));
    }

    [Test]
    public async Task ScientificRewriteDoesNotReparentSourceOperands()
    {
        var template = Template.Parse("2 x" + string.Concat(Enumerable.Repeat(" + 1", 180)),
            lexerOptions: new LexerOptions { Mode = ScriptMode.ScriptOnly, Lang = ScriptLang.Scientific, KeepTrivia = true });
        var context = new TemplateContext();
        var globals = new ScriptObject { ["x"] = 3 };
        context.PushGlobal(globals);
        var text = template.ToText();
        Assert.AreEqual(186, template.Evaluate(context));
        globals["x"] = 4;
        Assert.AreEqual(188, await template.EvaluateAsync(context));
        Assert.AreEqual(text, template.ToText());
    }

    [Test]
    public void TerminalSearchBacktracksPastEmptyBranchesInBothDirections()
    {
        var first = new ScriptLiteral(1);
        var last = new ScriptLiteral(2);
        ScriptNode tree = new ScriptList<ScriptNode> { new ScriptList<ScriptNode>(), first, last, new ScriptList<ScriptNode>() };
        for (var i = 0; i < 30000; i++) tree = new ScriptList<ScriptNode> { tree };
        Assert.AreSame(first, tree.FindFirstTerminal());
        Assert.AreSame(last, tree.FindLastTerminal());
        first.AddTrivias(Enumerable.Repeat(ScriptTrivia.Space, 4096), true);
        first.AddTrivia(ScriptTrivia.Comma, true);
        first.AddTrivia(ScriptTrivia.Space, true);
        tree.RemoveLeadingSpace();
        CollectionAssert.AreEqual(new[] { ScriptTrivia.Comma, ScriptTrivia.Space }, first.Trivias!.Before);
    }

    [Test]
    public void NestedFormattingPreservesEscapesDepthAndTruncatedPrefixes()
    {
        const int depth = 12000;
        object value = "\"\n";
        for (var i = 0; i < depth; i++) value = new ScriptObject { ["a"] = new ScriptArray { value } };
        var context = new TemplateContext { ObjectRecursionLimit = 0, LimitToString = 0 };
        var expected = string.Concat(Enumerable.Repeat("{a: [", depth)) + "\"\\\"\\n\"" + string.Concat(Enumerable.Repeat("]}", depth));
        Assert.AreEqual(expected, context.ObjectToString(value));
        context.ObjectRecursionLimit = 2 * depth;
        Assert.Throws<InvalidOperationException>(() => context.ObjectToString(value));
        context.ObjectRecursionLimit++;
        foreach (var limit in new[] { 1, 5, 5 * depth + 2, expected.Length - 1, expected.Length })
        {
            context.LimitToString = limit;
            Assert.AreEqual(expected[..limit] + "...", context.ObjectToString(value));
        }
        Assert.AreEqual("ok", context.ObjectToString("ok"));
    }

    [Test]
    public void SharedContainersAreNotCyclesAndDepthRecoversAfterFailure()
    {
        var child = new ScriptArray { 42 };
        var graph = new object[] { child, new List<object?> { child } };
        var context = new TemplateContext { ObjectRecursionLimit = 0, LimitToString = 0 };
        Assert.AreEqual("[[42], [[42]]]", context.ObjectToString(graph));
        child.Add(graph);
        Assert.Throws<InvalidOperationException>(() => context.ObjectToString(graph));
        child.RemoveAt(1);
        Assert.AreEqual("[[42], [[42]]]", context.ObjectToString(graph));

        context.RecursiveLimit = 1;
        context.EnterRecursive(null);
        try
        {
            Assert.Throws<ScriptRuntimeException>(() => context.EnterRecursive(null));
        }
        finally
        {
            context.ExitRecursive(null);
        }
        Assert.AreEqual("OK", Template.Parse("{{ string.upcase 'ok' }}").Render(context));
    }

    [Test]
    public void DeepCloneRetainsReadOnlyFlagsAndClonesSharedChildrenSeparately()
    {
        var shared = new ScriptArray { 1 };
        shared.ScriptObject.SetValue("name", "original", true);
        var leaf = new ScriptObject { ["a"] = shared, ["b"] = shared };
        ScriptObject root = leaf;
        for (var i = 0; i < 10000; i++) root = new ScriptObject { ["next"] = new ScriptArray { root } };
        root.SetReadOnly("next", true);
        var clone = (ScriptObject)root.Clone(true);
        Assert.False(clone.CanWrite("next"));
        for (var i = 0; i < 10000; i++) clone = (ScriptObject)((ScriptArray)clone["next"]!)[0]!;
        var first = (ScriptArray)clone["a"]!;
        first[0] = 2;
        Assert.AreEqual(1, shared[0]);
        Assert.AreEqual(1, ((ScriptArray)clone["b"]!)[0]);
        Assert.False(first.CanWrite("name"));
        Assert.AreEqual("original", first.ScriptObject["name"]);
        leaf["cycle"] = root;
        Assert.Throws<InvalidOperationException>(() => root.Clone(true));
    }

    [Test]
    public void DeepJsonElementImportPreservesObjectArrayOrderAndDuplicates()
    {
        const int depth = 10000;
        var input = string.Concat(Enumerable.Repeat("[{\"x\":", depth)) + "{\"a\":1,\"a\":2}" + string.Concat(Enumerable.Repeat("},3]", depth));
        using var document = JsonDocument.Parse(input, new JsonDocumentOptions { MaxDepth = depth * 2 + 1 });
        object? value = ScriptArray.From(document.RootElement);
        for (var i = 0; i < depth; i++)
        {
            var pair = (ScriptArray)value!;
            Assert.AreEqual(3m, pair[1]);
            value = ((ScriptObject)pair[0]!)["x"];
        }
        Assert.AreEqual(2m, ((ScriptObject)value!)["a"]);
    }

    [Test]
    public void ConcatenationIsLazyRepeatableAndStackSafe()
    {
        const int n = 20000;
        var start = new ScriptArray { -1 };
        var context = new TemplateContext { LoopLimit = 0 };
        IEnumerable left = start, right = start;
        for (var i = 0; i < n; i++)
        {
            left = ScriptRange.Concat(left, new[] { i })!;
            right = ArrayFunctions.Concat(context, default, new[] { i }, right)!;
        }
        start[0] = n;
        Assert.AreEqual(n, left.Cast<int>().First());
        CollectionAssert.AreEqual(Enumerable.Range(0, n).Prepend(n), left);
        CollectionAssert.AreEqual(Enumerable.Range(0, n).Reverse().Append(n), right);
    }

    [Test]
    public void ConcatChargesEachAncestorAndReleasesTheScopeOnEarlyExit()
    {
        var context = new TemplateContext { LoopLimit = 4 };
        var inner = ArrayFunctions.Concat(context, default, new[] { 1 }, new[] { 2 });
        var outer = (ScriptRange)ArrayFunctions.Concat(context, default, inner, new[] { 3 })!;
        using (var it = outer.GetEnumerator()) Assert.True(it.MoveNext());
        using (var it = outer.GetEnumerator())
        {
            Assert.True(it.MoveNext());
            Assert.AreEqual(1, it.Current);
            Assert.True(it.MoveNext());
            Assert.AreEqual(2, it.Current);
        }
        Assert.Throws<ScriptRuntimeException>(() => outer.ToArray());
        context.LoopLimit = 5;
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, outer);
    }

    [Test]
    public void EmptySharedConcatsStayLazyAndDoNotSkipHostIterators()
    {
        var context = new TemplateContext();
        var leaf = new ScriptArray();
        IEnumerable tree = leaf;
        for (var i = 0; i < 60; i++) tree = ArrayFunctions.Concat(context, default, tree, tree)!;
        Assert.False(tree.Cast<object>().Any());
        leaf.Add(7);
        using var it = tree.Cast<int>().GetEnumerator();
        Assert.True(it.MoveNext());
        Assert.AreEqual(7, it.Current);

        var reads = 0;
        IEnumerable Read() { if (++reads == 2) yield return 42; }
        var source = Read();
        // LINQ's ICollection fast paths can query Count (a separate enumeration).
        using var joined = ScriptRange.Concat(source, source)!.GetEnumerator();
        Assert.True(joined.MoveNext());
        Assert.AreEqual(42, joined.Current);
        Assert.False(joined.MoveNext());
        Assert.AreEqual(2, reads);
    }

    [Test]
    public async Task BreakReleasesLazyLoopBudgetBeforeNextStatement()
    {
        var template = Template.Parse("{{ r = [1,2,3] | array.reverse; for x in r; break; end; [1,2,3,4] | array.reverse | array.size }}");
        Assert.AreEqual("4", template.Render(new TemplateContext { LoopLimit = 5 }));
        Assert.AreEqual("4", await template.RenderAsync(new TemplateContext { LoopLimit = 5 }));
    }

    [Test]
    public async Task IndentedWritesStopAtSliceBoundary()
    {
        var context = new TemplateContext { CurrentIndent = "-" };
        context.Write("prefixa\nx\n", 6, 2);
        await context.WriteAsync("prefixb\ny\n", 6, 1);
        context.Write("\nc", 0, 2);
        Assert.AreEqual("a\n-b\n-c", context.Output.ToString());
    }

    [Test]
    public void ShiftChainsPreserveSingletonsAndObserveLateMutation()
    {
        var source = new ScriptArray { 0 };
        var range = new ScriptRange(source);
        for (var i = 1; i <= 20000; i++)
            range = i % 2 == 0 ? ScriptRange.ShiftLeft(range, i) : ScriptRange.ShiftRight(i, range);
        source[0] = -1;
        var expected = Enumerable.Range(1, 10000).Reverse().Select(i => 2 * i - 1)
            .Append(-1).Concat(Enumerable.Range(1, 10000).Select(i => 2 * i));
        CollectionAssert.AreEqual(expected, range);
        var appended = ScriptRange.ShiftLeft(ScriptRange.ShiftRight(null, source), source);
        using var it = appended.GetEnumerator();
        Assert.True(it.MoveNext());
        Assert.IsNull(it.Current);
        Assert.True(it.MoveNext());
        Assert.AreEqual(-1, it.Current);
        Assert.True(it.MoveNext());
        Assert.AreSame(source, it.Current);
    }

    [TestCase(1, "middle")]
    [TestCase(2, "outer")]
    public void NestedRangeReportsTheFailingAncestor(int budget, string file)
    {
        var context = new TemplateContext { LoopLimit = budget };
        var leaf = ArrayFunctions.Concat(context, new SourceSpan("leaf", default, default), new[] { 1 }, Array.Empty<int>());
        var middle = ArrayFunctions.Concat(context, new SourceSpan("middle", default, default), leaf, Array.Empty<int>());
        var root = ArrayFunctions.Concat(context, new SourceSpan("outer", default, default), middle, Array.Empty<int>());
        using var it = ((ScriptRange)root!).GetEnumerator();
        Assert.AreEqual(file, Assert.Throws<ScriptRuntimeException>(() => it.MoveNext())!.Span.FileName);
    }

    [Test]
    public void ArrayLeavesKeepTheirBoxedElementTypes()
    {
        var parts = ScriptRange.Concat(new uint[] { uint.MaxValue }, new[] { DayOfWeek.Sunday });
        var values = ScriptRange.Concat(new object[] { 1 }, parts)!.ToArray();
        Assert.AreEqual(typeof(int), values[0]!.GetType());
        Assert.AreEqual(typeof(uint), values[1]!.GetType());
        Assert.AreEqual(typeof(DayOfWeek), values[2]!.GetType());
    }

    [Test]
    public void EmptyRangesThroughWrappersStayLazy()
    {
        var start = new ScriptArray();
        var range = new ScriptRange(start);
        for (var i = 0; i < 60; i++) range = ScriptRange.Concat(range, new ScriptRange(range))!;
        Assert.False(range.Cast<int>().Any());
        start.Add(7);
        Assert.AreEqual(7, range.Cast<int>().First());

        range = new ScriptRange(start);
        for (var i = 0; i < 20000; i++) range = ScriptRange.Concat(null, range)!;
        Assert.AreEqual(1, range.Count);
        Assert.AreEqual(7, range[0]);
        Assert.True(range.Contains(7));
        Assert.AreEqual(0, range.IndexOf(7));
        CollectionAssert.AreEqual(new[] { 7 }, range);
        var output = new object?[] { 1, 2, 3 };
        range.CopyTo(output, 1);
        CollectionAssert.AreEqual(new[] { 1, 7, 3 }, output);
    }

    [Test]
    public void MixedVariablePathsHonorCustomRootsWithoutRecursion()
    {
        ScriptExpression expression = new CustomRoot();
        for (var i = 0; i < 10000; i++)
        {
            expression = new ScriptNestedExpression(new ScriptIndexerExpression
            {
                Target = new ScriptIsEmptyExpression { Target = new ScriptMemberExpression { Target = expression } }
            });
        }
        Assert.AreEqual("custom", ((IScriptVariablePath)expression).GetFirstPath());
        Assert.AreEqual("", new ScriptMemberExpression { Target = new ScriptLiteral(5) }.GetFirstPath());
    }

    private sealed class CustomRoot : ScriptMemberExpression
    {
        public override string GetFirstPath() => "custom";
    }

    [Test]
    public void NestedComparisonsRestoreDepthOnSuccessMismatchAndFailure()
    {
        var left = new ScriptArray { 1 };
        var leaf = new ScriptArray { 1 };
        var right = leaf;
        for (var i = 0; i < 15000; i++)
        {
            left = new ScriptArray { left, 2 };
            right = new ScriptArray { right, 2 };
        }
        var context = new TemplateContext { LoopLimit = 0, ObjectRecursionLimit = 15001 };
        object? Equal() => ScriptBinaryExpression.Evaluate(context, default, ScriptBinaryOperator.CompareEqual, left, right);
        Assert.AreEqual(true, Equal());
        leaf[0] = 2;
        Assert.AreEqual(false, Equal());
        context.ObjectRecursionLimit--;
        Assert.Throws<ScriptRuntimeException>(() => Equal());
        context.ObjectRecursionLimit++;
        leaf[0] = 1;
        context.LoopLimit = 30000;
        Assert.Throws<ScriptRuntimeException>(() => Equal());
        context.LoopLimit++;
        Assert.AreEqual(true, Equal());
    }

    [Test]
    public void UnlimitedComparisonRejectsCyclesButRevisitsSharedSiblings()
    {
        var context = new TemplateContext { LoopLimit = 0, ObjectRecursionLimit = 0 };
        var first = new ScriptArray();
        var second = new ScriptArray { first };
        first.Add(new ScriptArray { second });
        var left = new ScriptArray { first, first };
        var right = new ScriptArray { second, second };
        object? Compare() => ScriptBinaryExpression.Evaluate(context, default, ScriptBinaryOperator.CompareEqual, left, right);
        Assert.Throws<ScriptRuntimeException>(() => Compare());
        first[0] = 42;
        right[0] = right[1] = new ScriptArray { 42 };
        Assert.AreEqual(true, Compare());
    }

    [Test]
    public void OperatorArraysRetainConcreteTypesAndMemberCloneRules()
    {
        var leaf = new ScriptArray<object?> { 1 };
        ScriptArray<object?> value = leaf;
        for (var i = 0; i < 15000; i++) value = new ScriptArray<object?> { value };
        var context = new TemplateContext { ObjectRecursionLimit = 0, LimitToString = 0 };
        Assert.AreEqual(new string('[', 15001) + "1" + new string(']', 15001), context.ObjectToString(value));
        var clone = (ScriptArray<object?>)value.Clone(true);
        Assert.AreEqual(typeof(ScriptArray<object?>), clone.GetType());
        for (var i = 0; i < 15000; i++) clone = (ScriptArray<object?>)clone[0]!;
        Assert.AreNotSame(leaf, clone);
        var obj = new ScriptObject { ["child"] = leaf };
        Assert.AreSame(leaf, ((ScriptObject)obj.Clone(true))["child"]);
    }

    [Test]
    public void HostCloneDispatchAndReadOnlySnapshotFollowTheParent()
    {
        var array = new ScriptArray();
        var child = new CustomChild(array);
        var root = new ScriptObject { ["child"] = child };
        array.Add(child);
        Assert.AreEqual("virtual", ((ScriptObject)((ScriptObject)root.Clone(true))["child"]!)["marker"]);
        var copy = (ScriptArray)array.Clone(true);
        Assert.True(array.IsReadOnly);
        Assert.False(copy.IsReadOnly);
        Assert.AreEqual("interface", ((ScriptObject)copy[0]!)["marker"]);
    }

    private sealed class CustomChild(ScriptArray parent) : ScriptObject, IScriptObject
    {
        public override IScriptObject Clone(bool deep) => new ScriptObject { ["marker"] = "virtual" };
        IScriptObject IScriptObject.Clone(bool deep)
        {
            parent.IsReadOnly = true;
            return new ScriptObject { ["marker"] = "interface" };
        }
    }

    [Test]
    public void CustomNumberFormatReentryConsumesTheNumericLevel()
    {
        var context = new TemplateContext { ObjectRecursionLimit = 2 };
        context.PushCulture(new ReentrantCulture(context));
        Assert.Throws<InvalidOperationException>(() => context.ObjectToString(new ScriptArray { 1.5m }));
        context.PopCulture();
        Assert.AreEqual("[1.5]", context.ObjectToString(new ScriptArray { 1.5m }));
    }

    private sealed class ReentrantCulture(TemplateContext context) : CultureInfo("en-US")
    {
        public override object? GetFormat(Type? formatType)
        {
            if (formatType == typeof(NumberFormatInfo)) context.ObjectToString("probe");
            return base.GetFormat(formatType);
        }
    }

    [Test]
    public async Task IndentedOversizedChunkHonorsEarlierOutputLimit()
    {
        var context = new TemplateContext { CurrentIndent = "-", OutputLimit = 1, OnOutputLimit = ScriptLimitBehavior.Truncate };
        context.Write("a\nb", 0, 4);
        Assert.AreEqual("a...", context.Output.ToString());
        context = new TemplateContext { CurrentIndent = "-", OutputLimit = 1, OnOutputLimit = ScriptLimitBehavior.Throw };
        Assert.ThrowsAsync<ScriptRuntimeException>(async () => await context.WriteAsync("a\nb", 0, 4));
        await context.WriteAsync("z", 0, 1);
        Assert.AreEqual("z", context.Output.ToString());
    }

    [Test]
    public void JsonExportTracksOnlyAncestorsAndClosesEnumeratorsOnFailure()
    {
        var context = new TemplateContext { JsonMaxDepth = 1024, ObjectRecursionLimit = 0, LoopLimit = 0, LimitToString = 0 };
        var child = new ScriptObject { ["a"] = new ScriptArray { 1, "x" } };
        Assert.AreEqual("[{\"a\":[1,\"x\"]},{\"a\":[1,\"x\"]}]", ObjectFunctions.ToJson(context, new[] { child, child }));
        object nested = new ScriptArray();
        for (var i = 0; i < 900; i++) nested = new ScriptArray { nested };
        Assert.AreEqual(new string('[', 901) + new string(']', 901), ObjectFunctions.ToJson(context, nested));
        var order = new List<int>();
        IEnumerable Source(int id, object item)
        {
            try { yield return item; }
            finally { order.Add(id); }
        }
        var cyclic = new ScriptArray();
        cyclic.Add(cyclic);
        var outer = new ScriptRange(Source(1, new ScriptRange(Source(2, cyclic))));
        Assert.Throws<InvalidOperationException>(() => ObjectFunctions.ToJson(context, outer));
        CollectionAssert.AreEqual(new[] { 2, 1 }, order);
        Assert.AreEqual("[1]", ObjectFunctions.ToJson(context, new[] { 1 }));
    }

    [Test]
    public void JsonImportDoesNotPublishAPartiallyReadChild()
    {
        using var document = JsonDocument.Parse("{\"ok\":1,\"bad\":[2,1e100],\"later\":3}");
        var sentinel = new object();
        var target = new ScriptObject { ["bad"] = sentinel };
        Assert.Throws<FormatException>(() => target.Import(document.RootElement));
        Assert.AreEqual(1m, target["ok"]);
        Assert.AreSame(sentinel, target["bad"]);
        Assert.False(target.Contains("later"));
    }

    [Test]
    public void ObjectValuesRecoversAfterExceedingTheBudget()
    {
        var context = new TemplateContext { LoopLimit = 1 };
        var model = new ScriptObject { ["a"] = 4, ["b"] = 5 };
        Assert.Throws<ScriptRuntimeException>(() => ObjectFunctions.Values(context, model));
        model.Remove("a");
        CollectionAssert.AreEqual(new[] { 5 }, ObjectFunctions.Values(context, model));
    }

    [Test]
    public async Task ScientificProbeCannotChangeTheCurrentOperandSnapshot()
    {
        var right = new ScriptLiteral(2);
        var expression = new ScriptBinaryExpression { Left = new ScriptVariableGlobal("x"), Operator = ScriptBinaryOperator.Multiply, Right = right };
        var context = new TemplateContext { UseScientific = true };
        context.TryGetVariable = (TemplateContext _, SourceSpan _, ScriptVariable _, out object? value) =>
        {
            right.Value = 7;
            value = 3;
            return true;
        };
        Assert.AreEqual(6, expression.Evaluate(context));
        Assert.AreEqual(7, right.Value);
        right.Value = 5;
        Assert.AreEqual(15, await expression.EvaluateAsync(context));
    }

    [Test]
    public async Task ScientificRewriteUsesTheHostVisitorForNestedBinaryOperands()
    {
        var child = new SubstitutedBinary { Left = new ScriptLiteral(2), Operator = ScriptBinaryOperator.Multiply, Right = new ScriptLiteral(3) };
        var root = new ScriptBinaryExpression { Left = child, Operator = ScriptBinaryOperator.Multiply, Right = new ScriptLiteral(4) };
        var context = new TemplateContext { UseScientific = true };
        Assert.AreEqual(28, root.Evaluate(context));
        Assert.AreEqual(28, await root.EvaluateAsync(context));
    }

    private sealed class SubstitutedBinary : ScriptBinaryExpression
    {
        public override TResult Accept<TResult>(ScriptVisitor<TResult> visitor) => visitor.Visit(new ScriptLiteral(7));
    }

    [Test]
    public async Task ScientificRootOperatorIsReadBetweenLeftAndRightProbes()
    {
        var root = new ScriptBinaryExpression
        {
            Left = new ScriptVariableGlobal("x"), Operator = ScriptBinaryOperator.Multiply, Right = new ScriptVariableGlobal("y")
        };
        var context = new TemplateContext { UseScientific = true };
        context.TryGetVariable = (TemplateContext _, SourceSpan _, ScriptVariable variable, out object? value) =>
        {
            var left = variable.Name == "x";
            root.Operator = left ? ScriptBinaryOperator.Add : ScriptBinaryOperator.Multiply;
            value = left ? 2 : 3;
            return true;
        };
        Assert.AreEqual(5, root.Evaluate(context));
        Assert.AreEqual(5, await root.EvaluateAsync(context));
    }

    [Test]
    public async Task FailingIncludeArgumentsUnwindBeforeTheNextRender()
    {
        var caller = new ScriptFunctionCall();
        caller.Arguments.Add(new ScriptNamedArgument { Name = new ScriptVariableGlobal("arg"), Value = new ScriptVariableGlobal("missing") });
        var context = new TemplateContext { CurrentIndent = "-", StrictVariables = true, RecursiveLimit = 1 };
        var output = context.Output;
        var template = Template.Parse("ok");
        Assert.Throws<ScriptRuntimeException>(() => context.RenderTemplate(template, new ScriptArray(), caller));
        Assert.AreSame(output, context.Output);
        Assert.AreEqual("-", context.CurrentIndent);
        Assert.ThrowsAsync<ScriptRuntimeException>(async () => await context.RenderTemplateAsync(template, new ScriptArray(), caller));
        Assert.AreSame(output, context.Output);
        Assert.AreEqual("-", context.CurrentIndent);
        Assert.AreEqual("ok", await context.RenderTemplateAsync(template, new ScriptArray(), null));
    }

    [Test]
    public void SingleMemberSortObservesTheRuntimeKeySelectorContract()
    {
        var item = new SortProbe();
        var input = new List<SortProbe> { item };
        var expected = input.OrderBy(x => x.Key).ToList();
        var expectedCalls = item.Calls;
        item.Calls = 0;
        var result = ArrayFunctions.Sort(new TemplateContext(), default, input, "key");
        CollectionAssert.AreEqual(expected, result);
        Assert.AreEqual(expectedCalls, item.Calls);
    }

    private sealed class SortProbe
    {
        public int Calls;
        public int Key => ++Calls;
    }

    [Test]
    public void ReplacementLimitAppliesToTheResultIncludingNoMatch()
    {
        var context = new TemplateContext { LimitToString = 3 };
        Assert.AreEqual("a!b", StringFunctions.ReplaceFirst(context, "aXXb", "xx", "!"));
        Assert.AreEqual("ab!", StringFunctions.ReplaceFirst(context, "abA", "a", "!", true));
        Assert.Throws<InvalidOperationException>(() => StringFunctions.ReplaceFirst(context, "abc", "b", "xx"));
        Assert.Throws<InvalidOperationException>(() => StringFunctions.ReplaceFirst(context, "abcd", "z", ""));
        Assert.Throws<InvalidOperationException>(() => StringFunctions.ReplaceFirst(context, "abcd", "", ""));
    }

    [Test]
    public void ResetRefreshesCustomListAccessForTheSameModelType()
    {
        var context = new ChangingListContext();
        var template = Template.Parse("{{ model[0] }}");
        var model = new ScriptObject { ["model"] = new int[] { 0 } };
        context.PushGlobal(model);
        Assert.AreEqual("first", template.Render(context));
        context.Reset();
        context.Item = "second";
        context.PushGlobal(model);
        Assert.AreEqual("second", template.Render(context));
    }

    private sealed class ChangingListContext : TemplateContext
    {
        public string Item = "first";
        protected override IListAccessor? GetListAccessorImpl(object target, Type type) =>
            type == typeof(int[]) ? new SnapshotAccessor(Item) : base.GetListAccessorImpl(target, type);
    }

    private sealed class SnapshotAccessor(string item) : IListAccessor
    {
        public int GetLength(TemplateContext context, SourceSpan span, object target) => 1;
        public object GetValue(TemplateContext context, SourceSpan span, object target, int index) => item;
        public void SetValue(TemplateContext context, SourceSpan span, object target, int index, object? value) => throw new NotSupportedException();
    }

    [Test]
    public void NestedEmptyConcatDoesNotIntroduceACancellationPoint()
    {
        var context = new TemplateContext { CancellationToken = new System.Threading.CancellationToken(true) };
        var empty = ArrayFunctions.Concat(context, default, Array.Empty<int>(), Array.Empty<int>());
        var range = ArrayFunctions.Concat(context, default, empty, empty);
        Assert.False(range!.Cast<int>().Any());
        var withItem = ArrayFunctions.Concat(context, default, empty, new[] { 1 });
        Assert.Throws<ScriptAbortException>(() => withItem!.Cast<int>().First());
    }

    [Test]
    public void ShiftBudgetCountsOnlyReadItemsAndReportsTheFirstFailure()
    {
        var context = new TemplateContext { LoopLimit = 3 };
        var source = new ScriptRange(new[] { 10 });
        var appended = ScriptBinaryExpression.Evaluate(context, default, ScriptBinaryOperator.ShiftLeft, source, 20);
        var prepended = (ScriptRange)ScriptBinaryExpression.Evaluate(context, default, ScriptBinaryOperator.ShiftRight, 0, appended)!;
        CollectionAssert.AreEqual(new[] { 0, 10, 20 }, prepended);
        context.LoopLimit = 2;
        using var it = prepended.GetEnumerator();
        Assert.True(it.MoveNext());
        Assert.AreEqual(0, it.Current);
        Assert.True(it.MoveNext());
        Assert.AreEqual(10, it.Current);
        Assert.Throws<ScriptRuntimeException>(() => it.MoveNext());
    }

    [Test]
    public void MixedSortDoesNotRoundWideIntegersOrFractions()
    {
        object[] input = { 9007199254740993L, 9007199254740992d, 0.1d, 0.1m, uint.MaxValue, 1.0f, 1u, 1m, ulong.MaxValue, decimal.MaxValue };
        var result = ArrayFunctions.Sort(new TemplateContext(), default, input).Cast<object>().ToArray();
        CollectionAssert.AreEqual(new[] { 3, 2, 5, 6, 7, 4, 1, 0, 8, 9 }.Select(i => input[i].GetType()), result.Select(x => x.GetType()));
        Assert.AreSame(input[0], result[7]);
    }

    [Test]
    public void NewlineRemovalAndWordTruncationPreserveNonAsciiSpacing()
    {
        const string original = "  \u0085a\t  b\r\nc\u2028  ";
        Assert.AreEqual("  \u0085a\t  bc\u2028  ", StringFunctions.StripNewlines(original));
        Assert.AreSame(original, StringFunctions.Truncatewords(original, 3));
        Assert.AreEqual("a b!", StringFunctions.Truncatewords(original, 2, "!"));
        Assert.AreEqual("...", StringFunctions.Truncatewords(original, 0));
    }

    [Test]
    public void SparseModulusHandlesLastItemAndLargeStride()
    {
        var context = new TemplateContext();
        var values = new ScriptArray(Enumerable.Range(0, 65537));
        IEnumerable Mod(int step) => (IEnumerable)ScriptBinaryExpression.Evaluate(context, default, ScriptBinaryOperator.Modulus, values, step)!;
        CollectionAssert.AreEqual(new[] { 0, 32768, 65536 }, Mod(32768));
        CollectionAssert.AreEqual(new[] { 0 }, Mod(int.MaxValue));
        Assert.Throws<ScriptRuntimeException>(() => Mod(0));
    }
}
