// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

#if !SCRIBAN_NO_SYSTEM_TEXT_JSON
#nullable enable
using System;
using System.Text.Json;
using Scriban.Helpers;


namespace Scriban.Runtime {
    /// <summary>
    /// Extensions attached to an <see cref="JsonElement"/>.
    /// </summary>
    internal static class JsonElementExtensions {
        internal static object? ToScriban(this JsonElement model, TemplateContext? context = null)
        {
            context?.CheckAbort();
            var kind = model.ValueKind;
            if (kind is not (JsonValueKind.Array or JsonValueKind.Object)) return Scalar(model, kind);
            var container = CreateContainer(model, context);
            CopyContainer(model, container, context);
            return container;
        }

        private static IScriptObject CreateContainer(JsonElement model, TemplateContext? context)
        {
            // A limited conversion may stop well before the end of a large array.
            return model.ValueKind == JsonValueKind.Array
                ? new ScriptArray(context is null || context.LoopLimit == 0 ? model.GetArrayLength() : 0)
                : new ScriptObject();
        }

        private static object? Scalar(JsonElement model, JsonValueKind kind)
        {
            return kind switch {
                JsonValueKind.False => false,
                JsonValueKind.True => true,
                JsonValueKind.Null => null,
                JsonValueKind.Number => model.GetDecimal(),
                JsonValueKind.String => model.GetString(),
                JsonValueKind.Undefined => null,
                _ => throw new ArgumentOutOfRangeException(nameof(model), model.ValueKind, null)
            };
        }

        internal static void CopyToScriptObject(this JsonElement json, IScriptObject obj) => CopyContainer(json, obj, null);

        internal static void CopyToScriptArray(this JsonElement json, ScriptArray array) => CopyContainer(json, array, null);

        private static void CopyContainer(JsonElement json, IScriptObject target, TemplateContext? context)
        {
            using var loopScope = context?.EnterLoopScope();
            var frame = new Frame(json, target);
            if (!frame.ReadUntilChild(context, out var element)) return;
            using var parents = new TraversalStack<Frame>();
            while (true)
            {
                parents.Push(frame);
                frame = new Frame(element, CreateContainer(element, context));
                while (!frame.ReadUntilChild(context, out element))
                {
                    if (parents.Count == 0) return;
                    // Publish a child only after conversion succeeds, including on host imports.
                    var completed = frame.Target;
                    frame = parents.Pop();
                    frame.Add(completed);
                }
            }
        }

        private struct Frame
        {
            public readonly IScriptObject Target;
            private JsonElement.ArrayEnumerator _items;
            private JsonElement.ObjectEnumerator _properties;
            private string? _key;

            public Frame(JsonElement element, IScriptObject target) : this()
            {
                Target = target;
                if (target is ScriptArray) _items = element.EnumerateArray();
                else _properties = element.EnumerateObject();
            }

            // Consume each run of scalars in place. Only nested containers need a frame.
            public bool ReadUntilChild(TemplateContext? context, out JsonElement element)
            {
                if (Target is ScriptArray array)
                {
                    while (_items.MoveNext())
                    {
                        context?.StepLoop(context.CurrentSpan);
                        element = _items.Current;
                        var kind = element.ValueKind;
                        if (kind is JsonValueKind.Array or JsonValueKind.Object) return true;
                        array.Add(Scalar(element, kind));
                    }
                }
                else
                {
                    while (_properties.MoveNext())
                    {
                        context?.StepLoop(context.CurrentSpan);
                        var property = _properties.Current;
                        _key = property.Name;
                        element = property.Value;
                        var kind = element.ValueKind;
                        if (kind is JsonValueKind.Array or JsonValueKind.Object) return true;
                        Target.SetValue(_key, Scalar(element, kind), false);
                    }
                }
                element = default;
                return false;
            }

            public void Add(object? value)
            {
                if (Target is ScriptArray array) array.Add(value);
                // ReadUntilChild sets a non-null property name before adding an object member.
                else Target.SetValue(_key!, value, false);
            }
        }
    }
}
#endif
