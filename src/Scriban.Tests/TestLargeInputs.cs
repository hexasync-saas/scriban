// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license. See license.txt file in the project root for full license information.

using System;
using System.Collections;
using System.Collections.Generic;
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
