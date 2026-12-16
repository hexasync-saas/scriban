// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
#if !SCRIBAN_NO_SYSTEM_TEXT_JSON
using System.Text.Json;
#endif
using Scriban.Helpers;
using Scriban.Parsing;
using Scriban.Runtime;
using Scriban.Runtime.Accessors;
using Scriban.Syntax;

namespace Scriban.Functions
{
    /// <summary>
    /// Object functions available through the builtin object 'object'.
    /// </summary>
#if SCRIBAN_PUBLIC
    public
#else
    internal
#endif
    class ObjectFunctions : ScriptObject
    {
        /// <summary>
        /// The `default` value is returned if the input `value` is null or an empty string "". A string containing whitespace characters will not resolve to the default value.
        /// </summary>
        /// <param name="value">The input value to check if it is null or an empty string.</param>
        /// <param name="default">The default value to return if the input `value` is null or an empty string.</param>
        /// <returns>The `default` value is returned if the input `value` is null or an empty string "", otherwise it returns `value`</returns>
        /// <remarks>
        /// ```scriban-html
        /// {{ undefined_var | object.default "Yo" }}
        /// ```
        /// ```html
        /// Yo
        /// ```
        /// </remarks>
        public static object? Default(object? value, object? @default)
        {
            return value is null || (value is string text && string.IsNullOrEmpty(text)) ? @default : value;
        }

        /// <summary>
        /// The evaluates a string as a scriban expression or evaluate the passed function or return the passed value.
        /// </summary>
        /// <param name="context">The template context</param>
        /// <param name="span">The source span</param>
        /// <param name="value">The input value, either a scriban template in a string, or an alias function or directly a value.</param>
        /// <returns>The evaluation of the input value.</returns>
        /// <remarks>
        /// ```scriban-html
        /// {{ "1 + 2" | object.eval }}
        /// ```
        /// ```html
        /// 3
        /// ```
        /// </remarks>
        public static object? Eval(TemplateContext context, SourceSpan span, object? value)
        {
            if (value is null) return null;

            if (value is string templateStr)
            {
                // A string evaluating itself recurses: bound it by RecursiveLimit like include
                var caller = context.CurrentNode;
                context.EnterRecursive(caller);
                try
                {
                    var template = Template.Parse(templateStr, lexerOptions: new LexerOptions() { Lang = context.Language, Mode = ScriptMode.ScriptOnly });
                    if (template.HasErrors)
                    {
                        throw new ScriptRuntimeException(span, template.Messages.ToString());
                    }

                    var page = template.Page;
                    if (page is null)
                    {
                        return null;
                    }
                    if (page.Body is null)
                    {
                        return null;
                    }
                    var result = page.Body.Statements.Count == 1 ? context.Evaluate(page.Body.Statements[0]) : context.Evaluate(page);
                    return result;
                }
                catch (Exception ex)
                {
                    throw new ArgumentException(ex.Message, nameof(value));
                }
                finally
                {
                    context.ExitRecursive(caller);
                }
            }

            if (value is IScriptCustomFunction function)
            {
                return ScriptFunctionCall.Call(context, context.CurrentNode, function, false, null);
            }

            return value;
        }

        /// <summary>
        /// The evaluates a string as a scriban template or evaluate the passed function or return the passed value.
        /// </summary>
        /// <param name="context">The template context</param>
        /// <param name="span">The source span</param>
        /// <param name="value">The input value, either a scriban template in a string, or an alias function or directly a value.</param>
        /// <returns>The evaluation of the input value.</returns>
        /// <remarks>
        /// ```scriban-html
        /// {{ "This is a template text {{ 1 + 2 }}" | object.eval_template }}
        /// ```
        /// ```html
        /// This is a template text 3
        /// ```
        /// </remarks>
        public static object? EvalTemplate(TemplateContext context, SourceSpan span, object? value)
        {
            if (value is null) return null;

            if (value is string templateStr)
            {
                // A template evaluating itself recurses: bound it by RecursiveLimit like include
                var caller = context.CurrentNode;
                context.EnterRecursive(caller);
                try
                {
                    var template = Template.Parse(templateStr, lexerOptions: new LexerOptions() { Lang = context.Language, Mode = ScriptMode.Default });
                    var output = new StringBuilderOutput();
                    context.PushOutput(output);
                    try
                    {
                        if (template.Page is not null)
                        {
                            context.Evaluate(template.Page);
                        }
                    }
                    finally
                    {
                        context.PopOutput();
                    }
                    return output.ToString();
                }
                catch (Exception ex)
                {
                    throw new ArgumentException(ex.Message, nameof(value));
                }
                finally
                {
                    context.ExitRecursive(caller);
                }
            }

            if (value is IScriptCustomFunction function)
            {
                return ScriptFunctionCall.Call(context, context.CurrentNode, function, false, null);
            }

            return value;
        }

        /// <summary>
        /// Formats an object using specified format.
        /// </summary>
        /// <param name="context">The template context</param>
        /// <param name="span">The source span</param>
        /// <param name="value">The input value</param>
        /// <param name="format">The format string.</param>
        /// <param name="culture">The culture as a string (e.g `en-US`). By default the culture from <see cref="TemplateContext.CurrentCulture"/> is used</param>
        /// <remarks>
        /// ```scriban-html
        /// {{ 255 | object.format "X4" }}
        /// {{ 1523 | object.format "N2" "en-US" }}
        /// ```
        /// ```html
        /// 00FF
        /// 1,523.00
        /// ```
        /// </remarks>
        public static string Format(TemplateContext context, SourceSpan span, object? value, string? format, string? culture = null)
        {
            if (value is null)
            {
                return string.Empty;
            }
            format = format ?? string.Empty;
            if (!(value is IFormattable formattable))
            {
                throw new ScriptRuntimeException(span, $"Unexpected `{value}`. Must be a formattable object");
            }

            StringFunctions.VerifyFormatPrecision(context, format);
            return formattable.ToString(format, culture is not null ? MathFunctions.GetFormatCulture(culture) : context.CurrentCulture);
        }

        /// <summary>
        /// Checks if the specified object as the member `key`
        /// </summary>
        /// <param name="value">The input object.</param>
        /// <param name="key">The member name to check its existence.</param>
        /// <returns>**true** if the input object contains the member `key`; otherwise **false**</returns>
        /// <remarks>
        /// ```scriban-html
        /// {{ product | object.has_key "title" }}
        /// ```
        /// ```html
        /// true
        /// ```
        /// </remarks>
        public static bool HasKey(IDictionary<string, object?>? value, string? key)
        {
            if (value is null || key is null)
            {
                return false;
            }

            return value.ContainsKey(key);
        }

        /// <summary>
        /// Checks if the specified object as a value for the member `key`
        /// </summary>
        /// <param name="value">The input object.</param>
        /// <param name="key">The member name to check the existence of its value.</param>
        /// <returns>**true** if the input object contains the member `key` and has a value; otherwise **false**</returns>
        /// <remarks>
        /// ```scriban-html
        /// {{ product | object.has_value "title" }}
        /// ```
        /// ```html
        /// true
        /// ```
        /// </remarks>
        public static bool HasValue(IDictionary<string, object?>? value, string? key)
        {
            if (value is null || key is null)
            {
                return false;
            }
            return value.ContainsKey(key) && value[key] is not null;
        }

        /// <summary>
        /// Gets the members/keys of the specified value object.
        /// </summary>
        /// <param name="context">The template context</param>
        /// <param name="value">The input object.</param>
        /// <returns>A list with the member names/key of the input object</returns>
        /// <remarks>
        /// ```scriban-html
        /// {{ product | object.keys | array.sort }}
        /// ```
        /// ```html
        /// ["title", "type"]
        /// ```
        /// </remarks>
#pragma warning disable CS0108
        public static ScriptArray Keys(TemplateContext context, object? value)
#pragma warning restore CS0108
        {
            if (value is null) return new ScriptArray();
            if (value is IDictionary dict) return ToScriptArray(context, context.CurrentSpan, dict.Keys);
            if (value is IDictionary<string, object?> dictStringObject) return ToScriptArray(context, context.CurrentSpan, dictStringObject.Keys);
            if (value is IScriptObject scriptObj) return ToScriptArray(context, context.CurrentSpan, scriptObj.GetMembers());
            // Don't try to return members of a custom function
            if (value is IScriptCustomFunction) return new ScriptArray();

            var accessor = context.GetMemberAccessor(value);
            return ToScriptArray(context, context.CurrentSpan, accessor.GetMembers(context, context.CurrentSpan, value));
        }

        [ScriptMemberIgnore]
        public static int Size(object? value)
        {
            if (value is null)
            {
                return 0;
            }

            if (value is string)
            {
                return StringFunctions.Size((string) value);
            }

            if (value is IEnumerable)
            {
                return ArrayFunctions.Size((IEnumerable) value);
            }

            // Should we throw an exception?
            return 0;
        }

        /// <summary>
        /// Returns the size of the input object.
        /// - If the input object is a string, it will return the length
        /// - If the input is a list, it will return the number of elements
        /// - If the input is an object, it will return the number of members
        /// </summary>
        /// <param name="context">The template context</param>
        /// <param name="span">The source span</param>
        /// <param name="value">The input object.</param>
        /// <returns>The size of the input object.</returns>
        /// <remarks>
        /// ```scriban-html
        /// {{ [1, 2, 3] | object.size }}
        /// ```
        /// ```html
        /// 3
        /// ```
        /// </remarks>
        public static int Size(TemplateContext context, SourceSpan span, object? value)
        {
            if (value is null)
            {
                return 0;
            }

            if (value is string)
            {
                return StringFunctions.Size((string) value);
            }

            if (value is IEnumerable)
            {
                return ArrayFunctions.Size(context, span, (IEnumerable) value);
            }

            // Should we throw an exception?
            return 0;
        }

        /// <summary>
        /// Returns string representing the type of the input object. The type can be `string`, `boolean`, `number`, `array`, `iterator` and `object`
        /// </summary>
        /// <param name="value">The input object.</param>
        /// <remarks>
        /// ```scriban-html
        /// {{ null | object.typeof }}
        /// {{ true | object.typeof }}
        /// {{ 1 | object.typeof }}
        /// {{ 1.0 | object.typeof }}
        /// {{ "text" | object.typeof }}
        /// {{ 1..5 | object.typeof }}
        /// {{ [1,2,3,4,5] | object.typeof }}
        /// {{ {} | object.typeof }}
        /// {{ object | object.typeof }}
        /// ```
        /// ```html
        ///
        /// boolean
        /// number
        /// number
        /// string
        /// iterator
        /// array
        /// object
        /// object
        /// ```
        /// </remarks>
        public static string? Typeof(object? value)
        {
            // TODO: rewrite this in a major version with TemplateContext.GetTypeName
            if (value is null)
            {
                return null;
            }
            var type = value.GetType();
            var typeInfo = type;
            if (type == typeof(string))
            {
                return "string";
            }

            if (type == typeof(bool))
            {
                return "boolean";
            }

            // We assume that we are only using int/double/long for integers and shortcut to IsPrimitive
            if (type.IsPrimitiveOrDecimal())
            {
                return "number";
            }

            if (typeof(ScriptRange).IsAssignableFrom(typeInfo))
            {
                return "iterator";
            }

            // Test first IList, then IEnumerable
            if (typeof(IList).IsAssignableFrom(typeInfo))
            {
                return "array";
            }

            if ((!typeof(ScriptObject).IsAssignableFrom(typeInfo) && !typeof(IDictionary).IsAssignableFrom(typeInfo)) &&
                typeof(IEnumerable).IsAssignableFrom(typeInfo))
            {
                return "iterator";
            }

            return "object";
        }

        /// <summary>
        /// Returns string representing the type of the input object. The type can be `string`, `bool`, `byte`, `sbyte`, `ushort`, `short`, `uint`, `int`,
        /// `ulong`, `long`, `float`, `double`, `decimal`, `bigint`, `enum`, `range`, `array`, `function` and `object`
        /// </summary>
        /// <param name="value">The input object.</param>
        /// <remarks>
        /// This function is newer than object.typeof and returns more detailed results about the types (e.g instead of `number`, returns `int` or `double`)
        ///
        /// ```scriban-html
        /// {{ null | object.kind }}
        /// {{ true | object.kind }}
        /// {{ 1 | object.kind }}
        /// {{ 1.0 | object.kind }}
        /// {{ "text" | object.kind }}
        /// {{ 1..5 | object.kind }}
        /// {{ [1,2,3,4,5] | object.kind }}
        /// {{ {} | object.kind }}
        /// {{ object | object.kind }}
        /// ```
        /// ```html
        ///
        /// bool
        /// int
        /// double
        /// string
        /// range
        /// array
        /// object
        /// object
        /// ```
        /// </remarks>
#pragma warning disable 1573
        public static string? Kind(TemplateContext context, object? value)
#pragma warning restore 1573
        {
            if (value is null)
            {
                return null;
            }
            return context.GetTypeName(value);
        }

        /// <summary>
        /// Gets the member's values of the specified value object.
        /// </summary>
        /// <param name="context">The template context</param>
        /// <param name="value">The input object.</param>
        /// <returns>A list with the member values of the input object</returns>
        /// <remarks>
        /// ```scriban-html
        /// {{ product | object.values | array.sort }}
        /// ```
        /// ```html
        /// ["fruit", "Orange"]
        /// ```
        /// </remarks>
#pragma warning disable CS0108
        public static ScriptArray Values(TemplateContext context, object? value)
#pragma warning restore CS0108
        {
            if (value is null) return new ScriptArray();
            using var loopScope = context.EnterLoopScope();
            if (value.GetType() == typeof(ScriptObject))
            {
                var values = new ScriptArray();
                foreach (var entry in ((ScriptObject)value).Store.Values)
                {
                    context.StepLoop(context.CurrentSpan);
                    values.Add(entry.Value);
                }
                return values;
            }
            if (value is IDictionary<string, object?> dictStringObject)
            {
                var values = new ScriptArray();
                foreach (var memberValue in dictStringObject.Values)
                {
                    context.StepLoop(context.CurrentSpan);
                    values.Add(memberValue);
                }
                return values;
            }
            // Don't try to return values of a custom function
            if (value is IScriptCustomFunction) return new ScriptArray();

            var accessor = context.GetMemberAccessor(value);
            var scriptArray = new ScriptArray();
            foreach(var member in accessor.GetMembers(context, context.CurrentSpan, value))
            {
                context.StepLoop(context.CurrentSpan);
                _ = accessor.TryGetValue(context, context.CurrentSpan, value, member, out var memberValue);
                scriptArray.Add(memberValue);
            }
            return scriptArray;
        }

        private static ScriptArray ToScriptArray(TemplateContext context, SourceSpan span, IEnumerable values)
        {
            var result = new ScriptArray();
            using var loopScope = context.EnterLoopScope();
            var loopType = GetLoopType(values);
            foreach (var value in values)
            {
                context.StepLoop(span, loopType);
                result.Add(value);
            }

            return result;
        }

        private static TemplateContext.LoopType GetLoopType(IEnumerable values)
        {
            return values is IQueryable ? TemplateContext.LoopType.Queryable : TemplateContext.LoopType.Default;
        }

        /// <summary>
        /// Converts the json to a scriban value. Object, Array, string, etc.
        /// </summary>
        /// <param name="context">The template context, or null for the default JSON depth without an iteration budget.</param>
        /// <param name="json">The json to deserialize.</param>
        /// <returns>Returns the scriban value</returns>
        /// <exception cref="T:System.Text.Json.JsonException">The input is invalid JSON or exceeds JsonMaxDepth.</exception>
        /// <exception cref="ScriptRuntimeException">The shared iteration limit is exceeded.</exception>
        /// <exception cref="ScriptAbortException">The context's cancellation token is cancelled.</exception>
        /// <remarks>
        /// Array elements and object properties, including nested values, share the context's iteration budget.
        /// `TemplateContext.JsonMaxDepth` limits nested arrays and objects to 256 by default.
        ///
        /// ```scriban-html
        /// {{
        ///    obj = `{ "foo": 123 }` | object.from_json
        ///    obj.foo
        /// }}
        /// ```
        /// ```html
        /// 123
        /// ```
        /// </remarks>
        public static object? FromJson(TemplateContext? context, string json)
        {
#if SCRIBAN_NO_SYSTEM_TEXT_JSON
            throw new ScriptRuntimeException(context?.CurrentSpan ?? new SourceSpan(), "object.from_json is unavailable when System.Text.Json support is disabled.");
#else
            context?.CheckAbort();
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                MaxDepth = context?.JsonMaxDepth ?? TemplateContext.DefaultJsonMaxDepth
            });
            return doc.RootElement.ToScriban(context);
#endif
        }

        /// <summary>
        /// Converts the scriban value to JSON.
        /// </summary>
        /// <param name="context">The template context</param>
        /// <param name="value">The input object.</param>
        /// <returns>A JSON representation of the value</returns>
        /// <exception cref="InvalidOperationException">The JSON output exceeds LimitToString or the object graph is recursive or too deep.</exception>
        /// <remarks>
        /// `TemplateContext.JsonMaxDepth` allows 256 nested objects and arrays by default.
        /// Scalar values do not count as containers. A nonzero `ObjectRecursionLimit` set by the host also applies.
        ///
        /// ```scriban-html
        /// {{ { foo: "bar", baz: [1, 2, 3] } | object.to_json }}
        /// {{ true | object.to_json }}
        /// {{ null | object.to_json }}
        /// ```
        /// ```html
        /// {"foo":"bar","baz":[1,2,3]}
        /// true
        /// null
        /// ```
        /// `object.to_json` serializes primitive/scalar values and values implementing `IFormattable` directly with System.Text.Json. For these values, serialization does not use `TemplateContext.MemberFilter` or `TemplateContext.MemberRenamer`. Do not expose objects containing data that templates must not access; prefer explicit `ScriptObject` / `ScriptArray` models for untrusted templates.
        /// </remarks>
        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Serializing known primitive types, strings, and IFormattable values.")]
        [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Serializing known primitive types, strings, and IFormattable values.")]
        public static string ToJson(TemplateContext context, object? value)
        {
#if SCRIBAN_NO_SYSTEM_TEXT_JSON
            throw new ScriptRuntimeException(context?.CurrentSpan ?? new SourceSpan(), "object.to_json is unavailable when System.Text.Json support is disabled.");
#else
            if (value is IScriptCustomFunction) {
                throw new ArgumentOutOfRangeException(nameof(value), "Can not serialize functions to JSON.");
            }

            var maxDepth = context.JsonMaxDepth;
            var writerOptions = new JsonWriterOptions { MaxDepth = maxDepth };
            JsonSerializerOptions? serializerOptions = null;

            using var stream = new JsonLimitStream(context);
            // Dispose would flush pending tokens on failure and could mask the original
            // cancellation/iteration exception with a second string-limit exception.
            // This stream-backed writer only owns managed buffers.
            var writer = new Utf8JsonWriter(stream, writerOptions);
            using var loopScope = context.EnterLoopScope();
            using var parents = new TraversalStack<JsonFrame>();
            HashSet<object>? path = null;
            try
            {
                while (true)
                {
                    context.CheckAbort();
                    if (context.JsonObjectRecursionLimit != 0 && parents.Count >= context.JsonObjectRecursionLimit)
                        throw new InvalidOperationException("Structure is too deeply nested or contains reference loops.");

                    var type = value?.GetType() ?? typeof(object);
                    if (value is null or string or bool || type.IsPrimitiveOrDecimal() ||
                        (value is IFormattable && value is not IScriptObject))
                    {
                        if (value is string text) StringFunctions.VerifyResultStringLength(context, text.Length);
#if NET8_0_OR_GREATER
                        if (JsonSerializer.IsReflectionEnabledByDefault && value is int or long or bool or string)
                        {
                            switch (value)
                            {
                                case int i: writer.WriteNumberValue(i); break;
                                case long l: writer.WriteNumberValue(l); break;
                                case bool b: writer.WriteBooleanValue(b); break;
                                case string s: writer.WriteStringValue(s); break;
                            }
                        }
                        else
#endif
                        {
                            serializerOptions ??= context.GetJsonSerializerOptions(maxDepth);
                            JsonSerializer.Serialize(writer, value, type, serializerOptions);
                        }
                        writer.Flush();
                    }
                    else
                    {
                        if (!type.IsValueType && !(path ??= new HashSet<object>(ReferenceEqualityComparer.Default)).Add(value))
                            throw new InvalidOperationException("Structure is too deeply nested or contains reference loops.");
                        parents.Push(new JsonFrame(context, writer, value));
                    }

                    // Resume the nearest unfinished container. Never read ahead across
                    // a flush: a string-limit failure must precede the next host getter.
                    while (parents.Count != 0)
                    {
                        if (parents.Peek().TryRead(context, writer, out value)) break;
                        var frame = parents.Pop();
                        frame.Dispose();
                        if (frame.IsArray) writer.WriteEndArray();
                        else writer.WriteEndObject();
                        writer.Flush();
                        path?.Remove(frame.Container);
                    }
                    if (parents.Count == 0) break;
                }
            }
            finally
            {
                // As with nested foreach, unwind every enumerator even when a host
                // disposer throws. The outermost disposal failure takes precedence.
                Exception? failure = null;
                while (parents.Count > 0)
                {
                    try { parents.Pop().Dispose(); }
                    catch (Exception error) { failure = error; }
                }
                if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            }
            return Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length));
#endif
        }

#if !SCRIBAN_NO_SYSTEM_TEXT_JSON
        private struct JsonFrame : IDisposable
        {
            public readonly object Container;
            private readonly IEnumerator? _items;
            private readonly IObjectAccessor? _accessor;

            private Dictionary<string, ScriptObject.InternalValue>.Enumerator _members;

            public JsonFrame(TemplateContext context, Utf8JsonWriter writer, object container) : this()
            {
                Container = container;
                if (container is IList)
                {
                    writer.WriteStartArray();
                    _accessor = null;
                    _items = context.ToList(context.CurrentSpan, container)?.GetEnumerator();
                }
                else
                {
                    writer.WriteStartObject();
                    _accessor = context.GetMemberAccessor(container);
                    // Read each built-in pair once. Keep host member access, including
                    // custom comparer callbacks, on the normal accessor path.
                    if (_accessor == ScriptObjectAccessor.Default && container.GetType() == typeof(ScriptObject) &&
                        ((ScriptObject)container).Store.Comparer == EqualityComparer<string>.Default)
                        _members = ((ScriptObject)container).Store.GetEnumerator();
                    else
                        _items = _accessor.GetMembers(context, context.CurrentSpan, container).GetEnumerator();
                }
            }

            public bool IsArray => _accessor is null;

            public bool TryRead(TemplateContext context, Utf8JsonWriter writer, out object? value)
            {
                if (_accessor is null)
                {
                    if (_items is not null && _items.MoveNext())
                    {
                        value = _items.Current;
                        context.StepLoop(context.CurrentSpan);
                        return true;
                    }
                }
                else if (_items is null)
                {
                    if (_members.MoveNext())
                    {
                        context.StepLoop(context.CurrentSpan);
                        var pair = _members.Current;
                        WriteKey(context, writer, pair.Key);
                        value = pair.Value.Value;
                        return true;
                    }
                }
                else
                {
                    // Use generic Current, just like foreach over GetMembers.
                    var names = (IEnumerator<string>)_items;
                    while (names.MoveNext())
                    {
                        var member = names.Current;
                        context.StepLoop(context.CurrentSpan);
                        if (!_accessor.TryGetValue(context, context.CurrentSpan, Container, member, out value)) continue;
                        WriteKey(context, writer, member);
                        return true;
                    }
                }
                value = null;
                return false;
            }

            private static void WriteKey(TemplateContext context, Utf8JsonWriter writer, string member)
            {
                StringFunctions.VerifyResultStringLength(context, member.Length);
                writer.WritePropertyName(member);
                writer.Flush();
            }

            public void Dispose() => (_items as IDisposable)?.Dispose();
        }

        private sealed class JsonLimitStream : MemoryStream
        {
            private readonly TemplateContext _context;
            private long _characterCount;

            public JsonLimitStream(TemplateContext context)
            {
                _context = context;
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                // Utf8JsonWriter emits valid UTF-8. Count UTF-16 code units by leading bytes,
                // including writes split in the middle of a multi-byte sequence.
                long characters = 0;
                for (var i = offset; i < offset + count; i++)
                {
                    var b = buffer[i];
                    if (b < 0x80 || b >= 0xc0) characters++;
                    if (b >= 0xf0) characters++;
                }
                StringFunctions.VerifyResultStringLength(_context, _characterCount + characters);
                base.Write(buffer, offset, count);
                _characterCount += characters;
            }

        }
#endif

        private sealed class ReferenceEqualityComparer : IEqualityComparer<object>
        {
            internal static readonly ReferenceEqualityComparer Default = new ReferenceEqualityComparer();

            public new bool Equals(object? x, object? y)
            {
                return ReferenceEquals(x, y);
            }

            public int GetHashCode(object obj)
            {
                return RuntimeHelpers.GetHashCode(obj);
            }
        }

    }
}
