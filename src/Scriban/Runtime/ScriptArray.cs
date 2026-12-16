// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using Scriban.Functions;
using Scriban.Helpers;
using Scriban.Parsing;
using Scriban.Syntax;

namespace Scriban.Runtime
{
    /// <summary>
    /// Base runtime object for arrays.
    /// </summary>
    /// <seealso cref="object" />
    /// <seealso cref="System.Collections.IList" />
    [DebuggerDisplay("Count = {Count}")]
    [DebuggerTypeProxy(typeof(ScriptArray<>.DebugListView))]
#if SCRIBAN_PUBLIC
    public
#else
    internal
#endif
    class ScriptArray<T> : IList<T>, IList, IScriptObject, IScriptCustomBinaryOperation, IScriptTransformable
    {
        private List<T> _values;
        private bool _isReadOnly;

        // Attached ScriptObject is only created if needed
        private ScriptObject? _script;

        /// <summary>
        /// Initializes a new instance of the <see cref="ScriptArray"/> class.
        /// </summary>
        public ScriptArray()
        {
            _values = new List<T>();
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ScriptArray"/> class.
        /// </summary>
        /// <param name="capacity">The capacity.</param>
        public ScriptArray(int capacity)
        {
            _values = new List<T>(capacity);
        }

        public ScriptArray(T[] array)
        {
            if (array is null) throw new ArgumentNullException(nameof(array));
            _values = new List<T>(array);
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ScriptArray"/> class.
        /// </summary>
        /// <param name="values">The values.</param>
        public ScriptArray(IEnumerable<T> values)
        {
            this._values = new List<T>(values);
        }

        public ScriptArray(IEnumerable values)
        {
            this._values = new List<T>();
            foreach (var value in values)
            {
                ((IList)_values).Add(ConvertValue(value));
            }
        }

        public int Capacity
        {
            get => _values.Capacity;
            set => _values.Capacity = value;
        }

        public virtual bool IsReadOnly
        {
            get => _isReadOnly;
            set
            {
                if (_script is not null)
                {
                    _script.IsReadOnly = value;
                }
                _isReadOnly = value;
            }
        }

        /// <summary>Copies this array and optionally clones its script objects and attached members.</summary>
        /// <exception cref="InvalidOperationException">A deep copy encounters a cycle of built-in objects or arrays.</exception>
        public virtual IScriptObject Clone(bool deep)
        {
            if (deep && (GetType() == typeof(ScriptArray) || GetType() == typeof(ScriptArray<object?>)))
                return ScriptObject.CloneContainer(this);

            var array = (ScriptArray<T>) MemberwiseClone();
            array._script = null;
            if (deep)
            {
                array._values = new List<T>(_values.Count);
                foreach (var value in _values)
                {
                    var fromValue = value;
                    if (value is IScriptObject)
                    {
                        var fromObject = (IScriptObject)value;
                        fromValue = (T)fromObject.Clone(true);
                    }
                    array._values.Add(fromValue);
                }

                if (_script is not null)
                {
                    array._script = (ScriptObject)_script.Clone(true);
                }
            }
            else
            {
                array._values = new List<T>(_values);

                if (_script is not null)
                {
                    array._script = (ScriptObject)_script.Clone(false);
                }
            }
            return array;
        }

        internal ScriptObject? AttachedMembers
        {
            get => _script;
            set => _script = value;
        }

        public ScriptObject ScriptObject => _script ?? (_script = new ScriptObject() { IsReadOnly = IsReadOnly});

        public T[] ToArray() => _values.ToArray();

        public int Count => _values.Count;

        [AllowNull]
        public virtual T this[int index]
        {
            get
            {
                return _values[index];
            }
            set
            {
                if (index < 0)
                {
                    return;
                }

                this.AssertNotReadOnly();

                // Auto-expand the array in case of accessing a range outside the current value
                for (int i = _values.Count; i <= index; i++)
                {
                    _values.Add(default!); // Empty positions have the default value of T.
                }

                ((IList)_values)[index] = value;
            }
        }

        public virtual void Add([AllowNull] T item)
        {
            this.AssertNotReadOnly();
            // The public contract accepts null for reference types; keep value types unboxed.
            _values.Add(item!);
        }

        public void AddRange(IEnumerable<T> items)
        {
            if (items is null) throw new ArgumentNullException(nameof(items));
            foreach (var item in items)
            {
                Add(item);
            }
        }

        int IList.Add(object? value)
        {
            ((IList)_values).Add(ConvertValue(value));
            return 0;
        }

        bool IList.Contains(object? value)
        {
            return ((IList) _values).Contains(value);
        }

        public virtual void Clear()
        {
            this.AssertNotReadOnly();
            _values.Clear();
        }

        int IList.IndexOf(object? value)
        {
            return ((IList)_values).IndexOf(value);
        }

        void IList.Insert(int index, object? value)
        {
            ((IList)_values).Insert(index, ConvertValue(value));
        }

        public virtual bool Contains(T item)
        {
            return _values.Contains(item);
        }

        public virtual void CopyTo(T[] array, int arrayIndex)
        {
            _values.CopyTo(array, arrayIndex);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void CopyTo(int index, T[] array, int arrayIndex, int count)
        {
            _values.CopyTo(index, array, arrayIndex, count);
        }

        public virtual int IndexOf(T item)
        {
            return _values.IndexOf(item);
        }

        public virtual void Insert(int index, [AllowNull] T item)
        {
            this.AssertNotReadOnly();
            // Auto-expand the array in case of accessing a range outside the current value
            for (int i = _values.Count; i < index; i++)
            {
                _values.Add(default!); // Empty positions have the default value of T.
            }

            ((IList)_values).Insert(index, item);
        }

        void IList.Remove(object? value)
        {
            ((IList)_values).Remove(ConvertValue(value));
        }

        public virtual void RemoveAt(int index)
        {
            this.AssertNotReadOnly();
            if (index < 0 || index >= _values.Count)
            {
                return;
            }
            _values.RemoveAt(index);
        }

        object? IList.this[int index]
        {
            get => this[index];
            set => ((IList)_values)[index] = ConvertValue(value);
        }

        public virtual bool Remove(T item)
        {
            this.AssertNotReadOnly();
            return _values.Remove(item);
        }

        public List<T>.Enumerator GetEnumerator()
        {
            return _values.GetEnumerator();
        }

        bool IList.IsFixedSize => ((IList)_values).IsFixedSize;

        bool ICollection.IsSynchronized => ((ICollection)_values).IsSynchronized;

        object ICollection.SyncRoot => ((ICollection)_values).SyncRoot;

        bool IList.IsReadOnly => IsReadOnly;

        IEnumerator<T> IEnumerable<T>.GetEnumerator()
        {
            return _values.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return _values.GetEnumerator();
        }

        bool ICollection<T>.IsReadOnly => IsReadOnly;

        void ICollection.CopyTo(Array array, int index)
        {
            ((ICollection)_values).CopyTo(array, index);
        }

        public IEnumerable<string> GetMembers()
        {
            yield return "size";
            if (_script is not null)
            {
                foreach (var member in _script.GetMembers())
                {
                    yield return member;
                }
            }
        }

        public virtual bool Contains(string member)
        {
            return ScriptObject.Contains(member);
        }

        public virtual bool TryGetValue(TemplateContext? context, SourceSpan span, string member, out object? value)
        {
            if (member == "size")
            {
                value = Count;
                return true;
            }

            return ScriptObject.TryGetValue(context, span, member, out value);
        }

        public virtual bool CanWrite(string member)
        {
            if (member == "size")
            {
                return false;
            }

            return ScriptObject.CanWrite(member);
        }

        public virtual bool TrySetValue(TemplateContext? context, SourceSpan span, string member, object? value, bool readOnly)
        {
            return ScriptObject.TrySetValue(context, span, member, value, readOnly);
        }

        public virtual bool Remove(string member)
        {
            return ScriptObject.Remove(member);
        }

        public virtual void SetReadOnly(string member, bool readOnly)
        {
            ScriptObject.SetReadOnly(member, readOnly);
        }

        public bool TryEvaluate(TemplateContext context, SourceSpan span, ScriptBinaryOperator op, SourceSpan leftSpan, object? leftValue, SourceSpan rightSpan, object? rightValue, out object? result)
        {
            result = null;
            var leftArray = TryGetArray(leftValue);
            var rightArray = TryGetArray(rightValue);
            int intModifier = 0;
            var intSpan = leftSpan;

            var errorSpan = span;
            string? reason = null;
            switch (op)
            {
                case ScriptBinaryOperator.BinaryOr:
                case ScriptBinaryOperator.BinaryAnd:
                case ScriptBinaryOperator.CompareEqual:
                case ScriptBinaryOperator.CompareNotEqual:
                case ScriptBinaryOperator.CompareLessOrEqual:
                case ScriptBinaryOperator.CompareGreaterOrEqual:
                case ScriptBinaryOperator.CompareLess:
                case ScriptBinaryOperator.CompareGreater:
                case ScriptBinaryOperator.Add:
                    if (leftArray is null)
                    {
                        errorSpan = leftSpan;
                        reason = " Expecting an array for the left argument.";
                    }
                    if (rightArray is null)
                    {
                        errorSpan = rightSpan;
                        reason = " Expecting an array for the right argument.";
                    }
                    break;
                case ScriptBinaryOperator.Multiply:
                    if (leftArray is null && rightArray is null || leftArray is not null && rightArray is not null)
                    {
                        reason = " Expecting only one array for the left or right argument.";
                    }
                    else
                    {
                        intModifier = context.ToInt(span, leftArray is null ? leftValue : rightValue);
                        if (rightArray is null) intSpan = rightSpan;
                    }
                    break;
                case ScriptBinaryOperator.Divide:
                case ScriptBinaryOperator.DivideRound:
                case ScriptBinaryOperator.Modulus:
                    if (leftArray is null)
                    {
                        errorSpan = leftSpan;
                        reason = " Expecting an array for the left argument.";
                    }
                    else
                    {
                        intModifier = context.ToInt(span, rightValue);
                        intSpan = rightSpan;
                    }
                    break;
                case ScriptBinaryOperator.ShiftLeft:
                    if (leftArray is null)
                    {
                        errorSpan = leftSpan;
                        reason = " Expecting an array for the left argument.";
                    }
                    break;
                case ScriptBinaryOperator.ShiftRight:
                    if (rightArray is null)
                    {
                        errorSpan = rightSpan;
                        reason = " Expecting an array for the right argument.";
                    }
                    break;
                default:
                    reason = string.Empty;
                    break;
            }

            if (intModifier < 0)
            {
                errorSpan = intSpan;
                reason = $" Integer {intModifier} cannot be negative when multiplying";
            }

            if (reason is not null)
            {
                throw new ScriptRuntimeException(errorSpan, $"The operator `{op.ToText()}` is not supported between {context.GetTypeName(leftValue)} and {context.GetTypeName(rightValue)}.{reason}");
            }

            switch (op)
            {
                case ScriptBinaryOperator.BinaryOr:
                    if (leftArray is null || rightArray is null)
                    {
                        throw new ScriptRuntimeException(span, $"The operator `{op.ToText()}` requires array operands.");
                    }

                    result = new ScriptArray<T>(leftArray.Union(rightArray));
                    return true;

                case ScriptBinaryOperator.BinaryAnd:
                    if (leftArray is null || rightArray is null)
                    {
                        throw new ScriptRuntimeException(span, $"The operator `{op.ToText()}` requires array operands.");
                    }

                    result = new ScriptArray<T>(leftArray.Intersect(rightArray));
                    return true;

                case ScriptBinaryOperator.Add:
                    if (leftArray is null || rightArray is null)
                    {
                        throw new ScriptRuntimeException(span, $"The operator `{op.ToText()}` requires array operands.");
                    }

                    result = ArrayFunctions.Concat(leftArray, rightArray);
                    return true;

                case ScriptBinaryOperator.CompareEqual:
                case ScriptBinaryOperator.CompareNotEqual:
                case ScriptBinaryOperator.CompareLessOrEqual:
                case ScriptBinaryOperator.CompareGreaterOrEqual:
                case ScriptBinaryOperator.CompareLess:
                case ScriptBinaryOperator.CompareGreater:
                    if (leftArray is null || rightArray is null)
                    {
                        throw new ScriptRuntimeException(span, $"The operator `{op.ToText()}` requires array operands.");
                    }

                    result = CompareTo(context, span, op, leftArray, rightArray);
                    return true;

                case ScriptBinaryOperator.Multiply:
                {
                    // array with integer
                    var array = leftArray ?? rightArray;
                    if (array is null)
                    {
                        throw new ScriptRuntimeException(span, $"The operator `{op.ToText()}` requires an array operand.");
                    }
                    if (intModifier == 0)
                    {
                        result = new ScriptArray<T>();
                        return true;
                    }

                    if (array.Count == 0)
                    {
                        result = new ScriptArray<T>();
                        return true;
                    }

                    var resultLength = (long)intModifier * array.Count;
                    if (resultLength > int.MaxValue)
                    {
                        throw new ScriptRuntimeException(span, "Array multiplication result length exceeds the maximum supported array length.");
                    }

                    using var loopScope = context.EnterLoopScope();
                    context.StepLoop(span, resultLength + intModifier);
                    var newArray = new ScriptArray<T>((int)resultLength);
                    for (int i = 0; i < intModifier; i++)
                    {
                        newArray.AddRange(array);
                    }

                    result = newArray;
                    return true;
                }

                case ScriptBinaryOperator.Divide:
                case ScriptBinaryOperator.DivideRound:
                {
                    // array with integer
                    var array = leftArray ?? rightArray;
                    if (array is null)
                    {
                        throw new ScriptRuntimeException(span, $"The operator `{op.ToText()}` requires an array operand.");
                    }
                    if (intModifier == 0) throw new ScriptRuntimeException(intSpan, "Cannot divide by 0");

                    var newLength = array.Count / intModifier;
                    var newArray = new ScriptArray<T>(newLength);
                    for (int i = 0; i < newLength; i++)
                    {
                        newArray.Add(array[i]);
                    }

                    result = newArray;
                    return true;
                }

                case ScriptBinaryOperator.Modulus:
                {
                    // array with integer
                    var array = leftArray ?? rightArray;
                    if (array is null)
                    {
                        throw new ScriptRuntimeException(span, $"The operator `{op.ToText()}` requires an array operand.");
                    }
                    if (intModifier == 0) throw new ScriptRuntimeException(intSpan, "Cannot divide by 0");

                    var count = array.Count == 0 ? 0 : 1 + (array.Count - 1) / intModifier;
                    var newArray = new ScriptArray<T>(count);
                    // Widen the increment: the last stride can cross Int32.MaxValue.
                    for (long i = 0; i < array.Count; i += intModifier)
                    {
                        newArray.Add(array[(int)i]);
                    }

                    result = newArray;
                    return true;
                }

                case ScriptBinaryOperator.ShiftLeft:
                    if (leftArray is null)
                    {
                        throw new ScriptRuntimeException(leftSpan, "Expecting an array for the left argument.");
                    }

                    var newLeft = new ScriptArray<T>(leftArray);
                    ((IList)newLeft._values).Add(typeof(T) == typeof(object) ? ConvertValue(rightValue) : context.ToObject<T>(rightSpan, rightValue));
                    result = newLeft;
                    return true;

                case ScriptBinaryOperator.ShiftRight:
                    if (rightArray is null)
                    {
                        throw new ScriptRuntimeException(rightSpan, "Expecting an array for the right argument.");
                    }

                    var newRight = new ScriptArray<T>(rightArray);
                    ((IList)newRight._values).Insert(0, typeof(T) == typeof(object) ? ConvertValue(leftValue) : context.ToObject<T>(leftSpan, leftValue));
                    result = newRight;
                    return true;
            }

            return false;
        }

        private static ScriptArray<T>? TryGetArray(object? rightValue)
        {
            var rightArray = rightValue as ScriptArray<T>;
            if (rightArray is null)
            {
                var list = rightValue as IList;
                if (list is not null)
                {
                    rightArray = new ScriptArray<T>(list);
                }
                else if (rightValue is IEnumerable enumerable && !(rightValue is string))
                {
                    rightArray = new ScriptArray<T>(enumerable);
                }
            }
            return rightArray;
        }

        private static bool CompareTo(TemplateContext context, SourceSpan span, ScriptBinaryOperator op, ScriptArray<T> left, ScriptArray<T> right)
        {
            if (CompareLengths(op, left.Count, right.Count) is bool decided) return decided;

            using var loopScope = context.EnterLoopScope();
            TraversalStack<(ScriptArray<T> Left, ScriptArray<T> Right, int Index)>? parents = null;
            var index = 0;
            context.EnterObjectCompare(span);
            try
            {
                while (true)
                {
                    if (index >= left.Count)
                    {
                        if (parents is null || parents.Count == 0) return true;
                        context.ExitObjectCompare();
                        (left, right, index) = parents.Pop();
                        continue;
                    }

                    context.StepLoop(span);
                    var a = left[index];
                    var b = right[index++];
                    // Only bypass binary dispatch for two exact built-in arrays of
                    // the same element type. Host overrides still run in source order.
                    if (a is ScriptArray<T> childLeft && b is ScriptArray<T> childRight &&
                        IsBuiltin(childLeft) && IsBuiltin(childRight))
                    {
                        if (CompareLengths(op, childLeft.Count, childRight.Count) is bool result)
                        {
                            if (!result) return false;
                            continue;
                        }

                        parents ??= new TraversalStack<(ScriptArray<T>, ScriptArray<T>, int)>();
                        context.EnterObjectCompare(span);
                        parents.Push((left, right, index));
                        if (context.ObjectRecursionLimit == 0 && context.LoopLimit == 0)
                        {
                            // Floyd's slow cursor is already in the DFS path at half
                            // the child depth. Compare identities, never sibling values.
                            var slow = parents[parents.Count / 2];
                            if (ReferenceEquals(slow.Left, childLeft) && ReferenceEquals(slow.Right, childRight))
                                throw new ScriptRuntimeException(span, "Structure is too deeply nested or contains reference loops.");
                        }
                        left = childLeft;
                        right = childRight;
                        index = 0;
                    }
                    else if (ScriptBinaryExpression.Evaluate(context, span, op, a, b) is not true)
                    {
                        return false;
                    }
                }
            }
            finally
            {
                context.ExitObjectCompare();
                if (parents is not null)
                {
                    for (var i = 0; i < parents.Count; i++) context.ExitObjectCompare();
                    parents.Dispose();
                }
            }

            static bool IsBuiltin(ScriptArray<T> array) =>
                array.GetType() == typeof(ScriptArray) || array.GetType() == typeof(ScriptArray<T>);
        }

        // Equal lengths still require element-wise comparison (including the depth
        // check for two empty arrays) unless the operator is strictly false on empty.
        internal static bool? CompareLengths(ScriptBinaryOperator op, int left, int right)
        {
            if (left == right)
            {
                if (left == 0 && op is ScriptBinaryOperator.CompareNotEqual or ScriptBinaryOperator.CompareLess or ScriptBinaryOperator.CompareGreater)
                    return false;
                return null;
            }
            return op switch
            {
                ScriptBinaryOperator.CompareEqual => false,
                ScriptBinaryOperator.CompareNotEqual => true,
                ScriptBinaryOperator.CompareLess or ScriptBinaryOperator.CompareLessOrEqual => left < right,
                ScriptBinaryOperator.CompareGreater or ScriptBinaryOperator.CompareGreaterOrEqual => left > right,
                _ => throw new ArgumentOutOfRangeException(nameof(op))
            };
        }

        public Type ElementType => typeof(T);

        public virtual bool CanTransform(Type transformType)
        {
            return true;
        }

        public virtual bool Visit(TemplateContext context, SourceSpan span, Func<object?, bool> visit)
        {
            foreach (var item in this)
            {
                if (!visit(item)) return false;
            }
            return true;
        }

        public virtual object? Transform(TemplateContext context, SourceSpan span, Func<object?, object?> apply, Type destType)
        {
            if (apply is null) throw new ArgumentNullException(nameof(apply));
            var clone = (ScriptArray<T>)Clone(true);
            var values = clone._values;
            if (typeof(T) == typeof(object))
            {
                for (int i = 0; i < values.Count; i++)
                {
                    ((IList)values)[i] = ConvertValue(apply(values[i]));
                }
            }
            else
            {
                for (int i = 0; i < values.Count; i++)
                {
                    ((IList)values)[i] = context.ToObject<T>(span, apply(values[i]));
                }
            }

            return clone;
        }

        internal class DebugListView
        {
            private readonly ScriptArray<T> _collection;

            public DebugListView(ScriptArray<T> collection)
            {
                this._collection = collection;
            }

            [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
            public object?[] Items => _collection._values.Cast<object?>().ToArray();
        }

        [return: MaybeNull]
        private static T ConvertValue(object? value)
        {
            if (value is T typedValue)
            {
                return typedValue;
            }

            if (value is null)
            {
                if (default(T) is null)
                {
                    return default;
                }

                throw new ArgumentNullException(nameof(value));
            }

            return (T)Convert.ChangeType(value, typeof(T));
        }

    }

#if SCRIBAN_PUBLIC
    public
#else
    internal
#endif
    class ScriptArray : ScriptArray<object?>
    {
        public ScriptArray()
        {
        }

        public override object? this[int index]
        {
            get
            {
                if (index < 0 || index >= Count)
                {
                    return null;
                }

                return base[index];
            }
            set => base[index] = value;
        }

        public ScriptArray(int capacity) : base(capacity)
        {
        }

        public ScriptArray(IEnumerable<object?> values) : base(values)
        {
        }

        public ScriptArray(IEnumerable values) : base(values)
        {
        }

        /// <summary>
        /// Creates a new <see cref="ScriptArray"/> from the specified object.
        /// </summary>
        /// <param name="obj">The object to create the array from. Supports <see cref="IEnumerable"/> and, when System.Text.Json support is enabled, JsonElement arrays.</param>
        /// <returns>A new <see cref="ScriptArray"/> containing the elements from the specified object.</returns>
        /// <exception cref="ArgumentNullException">If <paramref name="obj"/> is null.</exception>
        /// <exception cref="ArgumentException">If <paramref name="obj"/> is not a supported type.</exception>
        [ScriptMemberIgnore]
        public static ScriptArray From(object? obj)
        {
            if (obj is null) throw new ArgumentNullException(nameof(obj));

#if !SCRIBAN_NO_SYSTEM_TEXT_JSON
            if (obj is System.Text.Json.JsonElement json)
            {
                if (json.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    var result = new ScriptArray(json.GetArrayLength());
                    json.CopyToScriptArray(result);
                    return result;
                }
                throw new ArgumentException($"Unsupported JsonElement ValueKind `{json.ValueKind}`. Expecting Array.", nameof(obj));
            }
#endif

            if (obj is IEnumerable enumerable)
            {
                var array = new ScriptArray();
                foreach (var item in enumerable)
                {
                    array.Add(item);
                }
                return array;
            }

#if !SCRIBAN_NO_SYSTEM_TEXT_JSON
            throw new ArgumentException($"Unsupported object type `{obj.GetType()}`. Expecting an IEnumerable or a JsonElement array.", nameof(obj));
#else
            throw new ArgumentException($"Unsupported object type `{obj.GetType()}`. Expecting an IEnumerable.", nameof(obj));
#endif
        }
    }
}
