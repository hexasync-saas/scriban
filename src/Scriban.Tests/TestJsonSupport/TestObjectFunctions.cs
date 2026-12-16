// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license. See license.txt file in the project root for full license information.

using System;
using System.Text.Json;
using System.Threading.Tasks;
using Scriban.Functions;
using Scriban.Runtime;
using Scriban.Syntax;


namespace Scriban.Tests.TestJsonSupport;

[TestFixture]
public class TestObjectFunctions {
    [Test]
    public void Can_parse_json()
    {
        var template = Template.Parse("""
            {{
                json = `{ "foo": { "bar": [{ "baz": 1 }, { "baz": 2 }, { "baz": 3 }] } }`
                obj = json | object.from_json
                obj.foo.bar[1].baz
            }}
            """
        );

        var result = template.Render();

        Assert.AreEqual("2", result);
    }

    [TestCase("""
        null
        """, """
        null
        """)]
    [TestCase("""
        true
        """, """
        true
        """)]
    [TestCase("""
        false
        """, """
        false
        """)]
    [TestCase("""
        "string"
        """, """
        "string"
        """)]
    [TestCase("""
        123
        """, """
        123
        """)]
    [TestCase("""
        123.45
        """, """
        123.45
        """)]
    [TestCase("""
        [1, 2, 3, {foo: "bar"}, { "baz": 123 }]
        """, """
        [1,2,3,{"foo":"bar"},{"baz":123}]
        """)]
    [TestCase("""
        { foo: { bar: [{ baz: 1 }, { baz: 2 }, { baz: 3 }] } }
        """, """
        {"foo":{"bar":[{"baz":1},{"baz":2},{"baz":3}]}}
        """)]
    public void Can_convert_ScribanValue_to_json(string scriban, string json)
    {
        var template = Template.Parse($$$"""
            {{ {{{scriban}}} | object.to_json }}
            """
        );

        var result = template.Render();

        Assert.AreEqual(json, result);
    }

    [Test]
    public void Can_convert_TypedModel_to_json()
    {
        var template = Template.Parse("""
            {{ model | object.to_json }}
            """
        );

        var result = template.Render(new {
            Model = new {
                Foo = "bar",
                Baz = new[] { 1, 2, 3 }
            }
        });

        Assert.AreEqual("""
            {"foo":"bar","baz":[1,2,3]}
            """, result);
    }

    [Test]
    public void To_json_should_respect_loop_limit()
    {
        var context = new TemplateContext
        {
            LoopLimit = 5
        };
        var template = Template.Parse("{{ [1, 2, 3, 4, 5, 6] | object.to_json }}");

        var exception = Assert.Throws<ScriptRuntimeException>(() => template.Render(context));

        StringAssert.Contains("iteration limit `5`", exception!.Message);
    }

    [Test]
    public void Can_handle_MemberRenamer_when_writing_json()
    {
        var template = Template.Parse("""
            {{ Model | object.to_json }}
            """
        );

        var model = new {
            Model = new {
                Foo = "bar",
                Baz = new[] { 1, 2, 3 }
            }
        };

        var result = template.Render(model, member => member.Name);

        Assert.AreEqual("""
            {"Foo":"bar","Baz":[1,2,3]}
            """, result);
    }

    [Test]
    public void Throws_when_serializing_function_to_json()
    {
        var template = Template.Parse("""
            {{
                func myFunc()
                    ret 1
                end

                object.to_json @myFunc
            }}
            """
        );

        var ex = Assert.Throws<ScriptRuntimeException>(() => {
            var result = template.Render();
        })!;

        Assert.AreEqual("<input>(6,20) : error : Can not serialize functions to JSON. (Parameter 'value')", ex.Message);
    }

    [Test]
    public void Throws_when_serializing_cyclic_object_graph_to_json()
    {
        var node = new JsonNode();
        node.Next = node;

        var template = Template.Parse("""
            {{ model | object.to_json }}
            """
        );

        var ex = Assert.Throws<ScriptRuntimeException>(() => template.Render(new { Model = node }))!;
        StringAssert.Contains("Structure is too deeply nested or contains reference loops.", ex.Message);
    }

    [Test]
    public void Throws_when_serializing_object_graph_beyond_recursion_limit_to_json()
    {
        var root = new JsonNode();
        root.Next = new JsonNode
        {
            Next = new JsonNode
            {
                Next = new JsonNode()
            }
        };

        var template = Template.Parse("""
            {{ model | object.to_json }}
            """
        );
        var context = new TemplateContext { ObjectRecursionLimit = 3 };
        var globals = new ScriptObject();
        globals.Import(new { Model = root });
        context.PushGlobal(globals);

        var ex = Assert.Throws<ScriptRuntimeException>(() => template.Render(context))!;
        StringAssert.Contains("Structure is too deeply nested or contains reference loops.", ex.Message);
    }

    [TestCase(256)]
    [TestCase(1024)]
    public async Task Json_depth_counts_containers_not_scalar_leaves(int depth)
    {
        var context = new TemplateContext();
        if (depth == 1024)
        {
            context.JsonMaxDepth = 1024;
            context.LoopLimit = 2048;
        }

        var json = Arrays(depth, "1.25");
        // from_json produces decimal, which goes through JsonSerializer, not the int fast path.
        var value = ObjectFunctions.FromJson(context, json);
        Assert.AreEqual(json, ObjectFunctions.ToJson(context, value));
        Assert.Catch<JsonException>(() => ObjectFunctions.FromJson(context, Arrays(depth + 1, "1.25")));
        Assert.Throws<InvalidOperationException>(() => ObjectFunctions.ToJson(context, new ScriptArray { value }));

        context.PushGlobal(new ScriptObject { ["input"] = json });
        var template = Template.Parse("{{ input | object.from_json | object.to_json }}");
        Assert.AreEqual(json, template.Render(context));
        Assert.AreEqual(json, await template.RenderAsync(context));
    }

    [Test]
    public void Json_limit_is_per_context_and_applies_to_empty_containers_and_objects()
    {
        var raised = new TemplateContext { JsonMaxDepth = 1024 };
        var ordinary = new TemplateContext { ObjectRecursionLimit = 0 };
        var json = Arrays(255, "{\"items\":[]}");
        var value = ObjectFunctions.FromJson(raised, json);
        Assert.AreEqual(json, ObjectFunctions.ToJson(raised, value));
        Assert.Catch<JsonException>(() => ObjectFunctions.FromJson(ordinary, json));
        Assert.Catch<JsonException>(() => ObjectFunctions.FromJson(null, json));
        Assert.Throws<InvalidOperationException>(() => ObjectFunctions.ToJson(ordinary, value));
        Assert.AreEqual(Arrays(256, "1"), ObjectFunctions.ToJson(ordinary, ObjectFunctions.FromJson(null, Arrays(256, "1"))));
    }

    [Test]
    public void Json_depth_can_change_after_first_use_and_reset_keeps_host_settings()
    {
        var context = new TemplateContext { JsonMaxDepth = 1 };
        var value = new ScriptObject { ["n"] = new ScriptArray { 1.5m } };
        Assert.AreEqual("[1.5]", ObjectFunctions.ToJson(context, value["n"]));
        Assert.Throws<InvalidOperationException>(() => ObjectFunctions.ToJson(context, value));
        context.JsonMaxDepth = 2;
        context.Reset();
        Assert.AreEqual("{\"n\":[1.5]}", ObjectFunctions.ToJson(context, value));
        context.JsonMaxDepth = 1;
        Assert.Catch<JsonException>(() => ObjectFunctions.FromJson(context, "{\"n\":[1.5]}"));
        Assert.Throws<InvalidOperationException>(() => ObjectFunctions.ToJson(context, value));
    }

    [TestCase(0)]
    [TestCase(-1)]
    public void Invalid_depth_does_not_disable_the_previous_limit(int depth)
    {
        var context = new TemplateContext { JsonMaxDepth = 1 };
        Assert.Throws<ArgumentOutOfRangeException>(() => context.JsonMaxDepth = depth);
        Assert.Catch<JsonException>(() => ObjectFunctions.FromJson(context, "[[]]"));
    }

    [Test]
    public void Raising_json_depth_does_not_relax_iteration_or_formatting_limits()
    {
        var context = new TemplateContext { JsonMaxDepth = 1024 };
        var json = Arrays(1024, "1");
        Assert.Throws<ScriptRuntimeException>(() => ObjectFunctions.FromJson(context, json));
        var value = ObjectFunctions.FromJson(new TemplateContext { JsonMaxDepth = 1024, LoopLimit = 1024 }, json);
        Assert.Throws<ScriptRuntimeException>(() => ObjectFunctions.ToJson(context, value));
        Assert.Throws<InvalidOperationException>(() => context.ObjectToString(value));
        context.LoopLimit = 1024;
        Assert.AreEqual(json, ObjectFunctions.ToJson(context, value));
        context.ObjectRecursionLimit = 20;
        Assert.Throws<InvalidOperationException>(() => ObjectFunctions.ToJson(context, value));
    }

    private static string Arrays(int depth, string leaf) => new string('[', depth) + leaf + new string(']', depth);

    private sealed class JsonNode
    {
        public JsonNode? Next { get; set; }
    }
}
