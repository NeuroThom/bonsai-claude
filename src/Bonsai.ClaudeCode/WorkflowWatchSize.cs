using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Threading;
using Bonsai.Expressions;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Provides a method for describing the size of one value flowing through the workflow as a
    /// short string, for a fixed list of types and nothing else.
    /// </summary>
    /// <remarks>
    /// The run-time type of the value is matched by full type name, walking up its base types, so
    /// the plugin needs no reference to the assemblies which define the types. Only the members
    /// named for each type are read. No value is ever converted to text, no collection is
    /// enumerated, and no element, pixel or payload byte is read. The members to read are
    /// resolved once per run-time type and cached. The describe method never throws.
    /// </remarks>
    static class WorkflowWatchSize
    {
        /// <summary>
        /// The full name of the OpenCV.Net image type.
        /// </summary>
        const string IplImageTypeName = "OpenCV.Net.IplImage";

        /// <summary>
        /// The full name of the OpenCV.Net matrix type.
        /// </summary>
        const string MatTypeName = "OpenCV.Net.Mat";

        /// <summary>
        /// The full name of the Harp message type.
        /// </summary>
        const string HarpMessageTypeName = "Bonsai.Harp.HarpMessage";

        /// <summary>
        /// The description to use for each run-time type seen so far, or <see langword="null"/>
        /// for a type outside the fixed list.
        /// </summary>
        static readonly ConcurrentDictionary<Type, Func<object, string>> Describers =
            new ConcurrentDictionary<Type, Func<object, string>>();

        /// <summary>
        /// The factory which resolves the description of a run-time type, held once so that a
        /// cache lookup allocates nothing.
        /// </summary>
        static readonly Func<Type, Func<object, string>> DescriberFactory = CreateDescriber;

        /// <summary>
        /// Describes the size of one value. A value of a type outside the fixed list is described
        /// by its run-time type name when that differs from the declared type, and not at all
        /// when it is the same.
        /// </summary>
        /// <param name="value">The value to describe, which is not kept.</param>
        /// <param name="declaredType">
        /// The declared type of the elements of the node's output sequence, or
        /// <see langword="null"/> if it is not known.
        /// </param>
        /// <returns>
        /// The description, such as <c>double[512]</c> or <c>3 items</c>, or
        /// <see langword="null"/> if there is nothing to say.
        /// </returns>
        public static string Describe(object value, Type declaredType)
        {
            if (value == null)
            {
                return "null";
            }

            Type type;
            try
            {
                type = value.GetType();
            }
            catch
            {
                return null;
            }

            try
            {
                var describer = Describers.GetOrAdd(type, DescriberFactory);
                if (describer != null)
                {
                    var size = describer(value);
                    if (size != null)
                    {
                        return size;
                    }
                }
            }
            catch
            {
                // A listed type whose member fails is described by its type name instead.
            }

            return DescribeType(type, declaredType);
        }

        /// <summary>
        /// Describes a value by the name of its run-time type, when that differs from the
        /// declared type.
        /// </summary>
        /// <param name="type">The run-time type of the value.</param>
        /// <param name="declaredType">The declared type, or <see langword="null"/>.</param>
        /// <returns>The type name, or <see langword="null"/> when the two types are the same.</returns>
        static string DescribeType(Type type, Type declaredType)
        {
            try
            {
                return type == declaredType ? null : WorkflowWatchListener.GetTypeName(type);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Resolves how to describe values of one run-time type, matching the fixed list in order.
        /// </summary>
        /// <param name="type">The run-time type.</param>
        /// <returns>
        /// The description of the type, which returns <see langword="null"/> when a member it
        /// reads has no value, or <see langword="null"/> if the type is outside the fixed list or
        /// lacks a member the list names.
        /// </returns>
        static Func<object, string> CreateDescriber(Type type)
        {
            if (type == typeof(string))
            {
                return DescribeString;
            }

            if (type.IsArray)
            {
                return CreateArrayDescriber(type);
            }

            for (var baseType = type; baseType != null; baseType = baseType.BaseType)
            {
                switch (baseType.FullName)
                {
                    case IplImageTypeName:
                        return CreateImageDescriber(baseType, "Width", "Height");
                    case MatTypeName:
                        return CreateImageDescriber(baseType, "Rows", "Cols");
                    case HarpMessageTypeName:
                        return CreateHarpMessageDescriber(baseType);
                }
            }

            if (typeof(ICollection).IsAssignableFrom(type))
            {
                return DescribeCollection;
            }

            return null;
        }

        /// <summary>
        /// Describes a string by its length.
        /// </summary>
        /// <param name="value">The string.</param>
        /// <returns>The description, such as <c>string, 12 characters</c>.</returns>
        static string DescribeString(object value)
        {
            return "string, " + Count(((string)value).Length, "character", "characters");
        }

        /// <summary>
        /// Describes a collection by its item count.
        /// </summary>
        /// <param name="value">The collection.</param>
        /// <returns>The description, such as <c>3 items</c>.</returns>
        static string DescribeCollection(object value)
        {
            return Count(((ICollection)value).Count, "item", "items");
        }

        /// <summary>
        /// Resolves how to describe an array by its element type and the length of each
        /// dimension, written the way C# writes an array creation.
        /// </summary>
        /// <param name="type">The array type.</param>
        /// <returns>The description of the type.</returns>
        static Func<object, string> CreateArrayDescriber(Type type)
        {
            // The element type of a jagged array is itself an array, whose brackets C# writes
            // after the lengths of the outer array, as in byte[4][].
            var elementType = type.GetElementType();
            var suffix = new StringBuilder();
            while (elementType.IsArray)
            {
                suffix.Append('[').Append(',', elementType.GetArrayRank() - 1).Append(']');
                elementType = elementType.GetElementType();
            }

            var prefix = WorkflowWatchListener.GetTypeName(elementType) + "[";
            var end = "]" + suffix;
            return value =>
            {
                var array = (Array)value;
                var text = new StringBuilder(prefix);
                for (int i = 0; i < array.Rank; i++)
                {
                    if (i > 0)
                    {
                        text.Append(", ");
                    }

                    text.Append(array.GetLength(i).ToString(CultureInfo.InvariantCulture));
                }

                return text.Append(end).ToString();
            };
        }

        /// <summary>
        /// Resolves how to describe an image or a matrix by its two dimensions, its depth and its
        /// number of channels.
        /// </summary>
        /// <param name="type">The listed type the run-time type matched.</param>
        /// <param name="firstName">The name of the property written first, such as <c>Width</c>.</param>
        /// <param name="secondName">The name of the property written second, such as <c>Height</c>.</param>
        /// <returns>
        /// The description of the type, or <see langword="null"/> if it lacks one of the properties.
        /// </returns>
        static Func<object, string> CreateImageDescriber(Type type, string firstName, string secondName)
        {
            var first = GetIntegerProperty(type, firstName);
            var second = GetIntegerProperty(type, secondName);
            var depth = GetEnumProperty(type, "Depth");
            var channels = GetIntegerProperty(type, "Channels");
            if (first == null || second == null || depth == null || channels == null)
            {
                return null;
            }

            return value =>
                ReadInteger(first, value) + " x " + ReadInteger(second, value) + ", " +
                ReadEnum(depth, value) + ", " +
                Count(ReadInteger(channels, value), "channel", "channels");
        }

        /// <summary>
        /// Resolves how to describe a Harp message by its message type, address, payload type and
        /// length in bytes.
        /// </summary>
        /// <param name="type">The listed type the run-time type matched.</param>
        /// <returns>
        /// The description of the type, or <see langword="null"/> if it lacks one of the properties.
        /// </returns>
        static Func<object, string> CreateHarpMessageDescriber(Type type)
        {
            var messageType = GetEnumProperty(type, "MessageType");
            var address = GetIntegerProperty(type, "Address");
            var payloadType = GetEnumProperty(type, "PayloadType");
            var messageBytes = GetProperty(type, "MessageBytes");
            if (messageType == null || address == null || payloadType == null ||
                messageBytes == null || messageBytes.PropertyType != typeof(byte[]))
            {
                return null;
            }

            return value =>
            {
                // Only the length of the message is read, never a byte of it.
                var bytes = (byte[])messageBytes.GetValue(value, null);
                if (bytes == null)
                {
                    return null;
                }

                return ReadEnum(messageType, value) + ", address " + ReadInteger(address, value) + ", " +
                    ReadEnum(payloadType, value) + ", " + Count(bytes.Length, "byte", "bytes");
            };
        }

        /// <summary>
        /// Returns the public instance property of a listed type with the specified name, if it
        /// can be read without arguments.
        /// </summary>
        /// <param name="type">The listed type.</param>
        /// <param name="name">The name of the property.</param>
        /// <returns>The property, or <see langword="null"/> if there is none.</returns>
        static PropertyInfo GetProperty(Type type, string name)
        {
            PropertyInfo property;
            try
            {
                property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            }
            catch (AmbiguousMatchException)
            {
                return null;
            }

            return property != null && property.CanRead && property.GetIndexParameters().Length == 0
                ? property
                : null;
        }

        /// <summary>
        /// Returns the property of a listed type with the specified name, if its type is an integer.
        /// </summary>
        /// <param name="type">The listed type.</param>
        /// <param name="name">The name of the property.</param>
        /// <returns>The property, or <see langword="null"/> if there is no such property.</returns>
        static PropertyInfo GetIntegerProperty(Type type, string name)
        {
            var property = GetProperty(type, name);
            if (property == null || property.PropertyType.IsEnum)
            {
                return null;
            }

            switch (Type.GetTypeCode(property.PropertyType))
            {
                case TypeCode.SByte:
                case TypeCode.Byte:
                case TypeCode.Int16:
                case TypeCode.UInt16:
                case TypeCode.Int32:
                case TypeCode.UInt32:
                case TypeCode.Int64:
                case TypeCode.UInt64:
                    return property;
                default:
                    return null;
            }
        }

        /// <summary>
        /// Returns the property of a listed type with the specified name, if its type is an enum.
        /// </summary>
        /// <param name="type">The listed type.</param>
        /// <param name="name">The name of the property.</param>
        /// <returns>The property, or <see langword="null"/> if there is no such property.</returns>
        static PropertyInfo GetEnumProperty(Type type, string name)
        {
            var property = GetProperty(type, name);
            return property != null && property.PropertyType.IsEnum ? property : null;
        }

        /// <summary>
        /// Reads an integer property of a value and writes it in the invariant culture.
        /// </summary>
        /// <param name="property">The property, whose type is an integer.</param>
        /// <param name="value">The value to read it from.</param>
        /// <returns>The number as text.</returns>
        static string ReadInteger(PropertyInfo property, object value)
        {
            return Convert.ToInt64(property.GetValue(value, null), CultureInfo.InvariantCulture)
                .ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Reads an enum property of a value and writes the name of its member.
        /// </summary>
        /// <param name="property">The property, whose type is an enum.</param>
        /// <param name="value">The value to read it from.</param>
        /// <returns>The name of the enum member, or its number when it has no name.</returns>
        static string ReadEnum(PropertyInfo property, object value)
        {
            return Enum.Format(property.PropertyType, property.GetValue(value, null), "G");
        }

        /// <summary>
        /// Writes a count followed by its unit, in the singular for exactly one.
        /// </summary>
        /// <param name="count">The count.</param>
        /// <param name="singular">The unit in the singular.</param>
        /// <param name="plural">The unit in the plural.</param>
        /// <returns>The count and its unit, such as <c>3 items</c>.</returns>
        static string Count(long count, string singular, string plural)
        {
            return count.ToString(CultureInfo.InvariantCulture) + " " + (count == 1 ? singular : plural);
        }

        /// <summary>
        /// Writes a count, already written as text, followed by its unit, in the singular for
        /// exactly one.
        /// </summary>
        /// <param name="count">The count as text in the invariant culture.</param>
        /// <param name="singular">The unit in the singular.</param>
        /// <param name="plural">The unit in the plural.</param>
        /// <returns>The count and its unit, such as <c>3 channels</c>.</returns>
        static string Count(string count, string singular, string plural)
        {
            return count + " " + (count == "1" ? singular : plural);
        }
    }

    /// <summary>
    /// Represents a subscription to the <see cref="InspectBuilder.Output"/> sequence of one node,
    /// which describes the size of at most one value per second and keeps only that description.
    /// </summary>
    /// <remarks>
    /// Values arrive synchronously on whatever thread the node emits on, inside the running
    /// workflow, where an exception thrown by an observer becomes an error in the workflow. Every
    /// observer callback here therefore catches every exception, takes no lock and never blocks.
    /// A value callback first checks the time and returns at once for every value but the first
    /// in each second. No value is referred to once its callback returns. The subscription is
    /// created and disposed on the UI thread only.
    /// </remarks>
    sealed class WorkflowWatchSizeSubscription : IDisposable
    {
        /// <summary>
        /// The shortest time between two values described, in seconds.
        /// </summary>
        public const double DescribeInterval = 1.0;

        /// <summary>
        /// The list of inner subscriptions held while none are active.
        /// </summary>
        static readonly ValueObserver[] NoSubscriptions = new ValueObserver[0];

        /// <summary>
        /// The list of inner subscriptions which marks the subscription as disposed. Its
        /// identity, not its contents, is what matters.
        /// </summary>
        static readonly ValueObserver[] DisposedSubscriptions = new ValueObserver[0];

        /// <summary>
        /// The declared type of the elements of the node's output sequence.
        /// </summary>
        readonly Type declaredType;

        /// <summary>
        /// Describes the size of one value.
        /// </summary>
        readonly Func<object, Type, string> describe;

        /// <summary>
        /// Returns the present <see cref="Stopwatch"/> timestamp.
        /// </summary>
        readonly Func<long> getTimestamp;

        /// <summary>
        /// The shortest time between two values described, in <see cref="Stopwatch"/> ticks.
        /// </summary>
        readonly long describeTicks;

        /// <summary>
        /// The subscription to the outer output sequence.
        /// </summary>
        IDisposable outputSubscription;

        /// <summary>
        /// The observers of the inner sequences which are still subscribed. The array is never
        /// changed in place. It is replaced with <see cref="Interlocked.CompareExchange{T}"/>.
        /// </summary>
        ValueObserver[] subscriptions = NoSubscriptions;

        /// <summary>
        /// The <see cref="Stopwatch"/> timestamp before which no further value is described.
        /// </summary>
        long nextDescribeTimestamp = long.MinValue;

        /// <summary>
        /// The description of the most recent value described, or <see langword="null"/>.
        /// </summary>
        string lastSize;

        /// <summary>
        /// A value indicating whether the subscription has been disposed.
        /// </summary>
        bool disposed;

        /// <summary>
        /// Initializes a new instance of the <see cref="WorkflowWatchSizeSubscription"/> class
        /// and subscribes it to the specified output sequence.
        /// </summary>
        /// <param name="output">
        /// The output sequence of a node, which emits one inner sequence of values per
        /// subscription made to the node.
        /// </param>
        /// <param name="declaredType">The declared type of the elements of the node's output sequence.</param>
        public WorkflowWatchSizeSubscription(IObservable<IObservable<object>> output, Type declaredType)
            : this(output, declaredType, WorkflowWatchSize.Describe, Stopwatch.GetTimestamp)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="WorkflowWatchSizeSubscription"/> class
        /// with the specified description and clock, and subscribes it to the specified output
        /// sequence.
        /// </summary>
        /// <param name="output">
        /// The output sequence of a node, which emits one inner sequence of values per
        /// subscription made to the node.
        /// </param>
        /// <param name="declaredType">The declared type of the elements of the node's output sequence.</param>
        /// <param name="describe">Describes the size of one value.</param>
        /// <param name="getTimestamp">Returns the present <see cref="Stopwatch"/> timestamp.</param>
        internal WorkflowWatchSizeSubscription(
            IObservable<IObservable<object>> output,
            Type declaredType,
            Func<object, Type, string> describe,
            Func<long> getTimestamp)
        {
            if (output == null)
            {
                throw new ArgumentNullException(nameof(output));
            }

            this.declaredType = declaredType;
            this.describe = describe ?? throw new ArgumentNullException(nameof(describe));
            this.getTimestamp = getTimestamp ?? throw new ArgumentNullException(nameof(getTimestamp));
            describeTicks = (long)(DescribeInterval * Stopwatch.Frequency);
            try
            {
                outputSubscription = output.Subscribe(new OutputObserver(this));
            }
            catch
            {
                // a replayed inner sequence may already be subscribed when the outer one fails
                Dispose();
                throw;
            }
        }

        /// <summary>
        /// Gets the description of the most recent value described, or <see langword="null"/>
        /// if no value has been described or there was nothing to say about it.
        /// </summary>
        public string LastSize
        {
            get { return Volatile.Read(ref lastSize); }
        }

        /// <summary>
        /// Gets the number of inner sequences the subscription is still subscribed to.
        /// </summary>
        public int SubscriptionCount
        {
            get { return Volatile.Read(ref subscriptions).Length; }
        }

        /// <summary>
        /// Subscribes to one inner sequence of values. Called from the outer observer, on
        /// whatever thread the node is subscribed on.
        /// </summary>
        /// <param name="values">The inner sequence of one subscription to the node.</param>
        void SubscribeValues(IObservable<object> values)
        {
            var observer = new ValueObserver(this);
            observer.Subscription = values.Subscribe(observer);
            if (!TryAdd(observer))
            {
                // the subscription was disposed while the inner sequence was being subscribed
                observer.Subscription.Dispose();
                return;
            }

            // The inner sequence may have ended before it was added, and is then removed again.
            if (observer.Ended)
            {
                Remove(observer);
            }
        }

        /// <summary>
        /// Describes a value if no value has been described within the last second, and keeps
        /// only the description. Called on whatever thread the node emits on.
        /// </summary>
        /// <param name="value">The value, which is not kept.</param>
        void OnValue(object value)
        {
            var timestamp = getTimestamp();
            var next = Interlocked.Read(ref nextDescribeTimestamp);
            if (timestamp < next)
            {
                return;
            }

            // Values of different subscriptions to the node may arrive at once on different
            // threads, and only the one which moves the time on describes its value.
            if (Interlocked.CompareExchange(ref nextDescribeTimestamp, timestamp + describeTicks, next) != next)
            {
                return;
            }

            Volatile.Write(ref lastSize, describe(value, declaredType));
        }

        /// <summary>
        /// Adds the observer of an inner sequence to the subscriptions, unless the subscription
        /// has been disposed.
        /// </summary>
        /// <param name="observer">The observer to add.</param>
        /// <returns>
        /// <see langword="true"/> if the observer was added, or <see langword="false"/> if the
        /// subscription has been disposed.
        /// </returns>
        bool TryAdd(ValueObserver observer)
        {
            while (true)
            {
                var current = Volatile.Read(ref subscriptions);
                if (current == DisposedSubscriptions)
                {
                    return false;
                }

                var next = new ValueObserver[current.Length + 1];
                Array.Copy(current, next, current.Length);
                next[current.Length] = observer;
                if (Interlocked.CompareExchange(ref subscriptions, next, current) == current)
                {
                    return true;
                }
            }
        }

        /// <summary>
        /// Removes the observer of an inner sequence from the subscriptions, if it is there.
        /// </summary>
        /// <param name="observer">The observer to remove.</param>
        void Remove(ValueObserver observer)
        {
            while (true)
            {
                var current = Volatile.Read(ref subscriptions);
                var index = Array.IndexOf(current, observer);
                if (index < 0)
                {
                    return;
                }

                ValueObserver[] next;
                if (current.Length == 1)
                {
                    next = NoSubscriptions;
                }
                else
                {
                    next = new ValueObserver[current.Length - 1];
                    Array.Copy(current, 0, next, 0, index);
                    Array.Copy(current, index + 1, next, index, current.Length - index - 1);
                }

                if (Interlocked.CompareExchange(ref subscriptions, next, current) == current)
                {
                    return;
                }
            }
        }

        /// <summary>
        /// Releases every subscription held: the outer output sequence and every inner sequence
        /// still subscribed. The description of the last value described is kept.
        /// </summary>
        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            DisposeSubscription(outputSubscription);
            outputSubscription = null;
            var current = Interlocked.Exchange(ref subscriptions, DisposedSubscriptions);
            foreach (var observer in current)
            {
                DisposeSubscription(observer.Subscription);
            }
        }

        /// <summary>
        /// Disposes one subscription. A failure is traced rather than thrown, because the
        /// subscription is disposed from editor event handlers and the remaining subscriptions
        /// must still be released.
        /// </summary>
        /// <param name="subscription">The subscription to dispose, or <see langword="null"/>.</param>
        static void DisposeSubscription(IDisposable subscription)
        {
            if (subscription == null)
            {
                return;
            }

            try
            {
                subscription.Dispose();
            }
            catch (Exception ex)
            {
                Trace.TraceError("{0}", ex);
            }
        }

        /// <summary>
        /// Represents the observer of the outer output sequence, which subscribes to each inner
        /// sequence as it arrives.
        /// </summary>
        sealed class OutputObserver : IObserver<IObservable<object>>
        {
            /// <summary>
            /// The subscription this observer reports to.
            /// </summary>
            readonly WorkflowWatchSizeSubscription owner;

            /// <summary>
            /// Initializes a new instance of the <see cref="OutputObserver"/> class.
            /// </summary>
            /// <param name="subscription">The subscription this observer reports to.</param>
            public OutputObserver(WorkflowWatchSizeSubscription subscription)
            {
                owner = subscription;
            }

            /// <summary>
            /// Subscribes to a new inner sequence. Never throws.
            /// </summary>
            /// <param name="value">The inner sequence of one subscription to the node.</param>
            public void OnNext(IObservable<object> value)
            {
                try
                {
                    if (value != null)
                    {
                        owner.SubscribeValues(value);
                    }
                }
                catch
                {
                    // An exception thrown here would become an error in the user's workflow.
                }
            }

            /// <summary>
            /// Ignores the end of the outer sequence. Never throws.
            /// </summary>
            /// <param name="error">The error which ended the sequence.</param>
            public void OnError(Exception error)
            {
            }

            /// <summary>
            /// Ignores the end of the outer sequence. Never throws.
            /// </summary>
            public void OnCompleted()
            {
            }
        }

        /// <summary>
        /// Represents the observer of one inner sequence of values, which passes each value to
        /// the subscription to be described or skipped, and refers to none of them afterwards.
        /// </summary>
        sealed class ValueObserver : IObserver<object>
        {
            /// <summary>
            /// The subscription this observer reports to.
            /// </summary>
            readonly WorkflowWatchSizeSubscription owner;

            /// <summary>
            /// The subscription to the inner sequence.
            /// </summary>
            volatile IDisposable subscription;

            /// <summary>
            /// A value indicating whether the inner sequence has ended.
            /// </summary>
            volatile bool ended;

            /// <summary>
            /// Initializes a new instance of the <see cref="ValueObserver"/> class.
            /// </summary>
            /// <param name="sizeSubscription">The subscription this observer reports to.</param>
            public ValueObserver(WorkflowWatchSizeSubscription sizeSubscription)
            {
                owner = sizeSubscription;
            }

            /// <summary>
            /// Gets or sets the subscription to the inner sequence.
            /// </summary>
            public IDisposable Subscription
            {
                get { return subscription; }
                set { subscription = value; }
            }

            /// <summary>
            /// Gets a value indicating whether the inner sequence has ended.
            /// </summary>
            public bool Ended
            {
                get { return ended; }
            }

            /// <summary>
            /// Passes one value to the subscription. Never throws and takes no lock.
            /// </summary>
            /// <param name="value">The value, which is not kept.</param>
            public void OnNext(object value)
            {
                try
                {
                    owner.OnValue(value);
                }
                catch
                {
                    // An exception thrown here would become an error in the user's workflow.
                }
            }

            /// <summary>
            /// Marks the inner sequence as over. Never throws.
            /// </summary>
            /// <param name="error">The error which ended the sequence.</param>
            public void OnError(Exception error)
            {
                OnCompleted();
            }

            /// <summary>
            /// Marks the inner sequence as over. Never throws.
            /// </summary>
            public void OnCompleted()
            {
                try
                {
                    ended = true;
                    owner.Remove(this);
                }
                catch
                {
                    // An exception thrown here would become an error in the user's workflow.
                }
            }
        }
    }
}
