using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Reactive.Subjects;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using Bonsai.Harp;
using OpenCV.Net;
using Xunit;

namespace Bonsai.ClaudeCode.Tests
{
    /// <summary>
    /// The description of value sizes, and the subscription which describes at most one value per
    /// second. The OpenCV.Net and Bonsai.Harp types are stood in for by classes of the same full
    /// names in this assembly, since the plugin matches them by name.
    /// </summary>
    public class WorkflowWatchSizeTests
    {
        #region Stand-ins which break the rules

        /// <summary>
        /// Defines, in an assembly of its own, a type with the specified full name deriving from
        /// the specified base type, so a listed name can be given to a type which lacks a listed
        /// property.
        /// </summary>
        static object CreateInstanceNamed(string fullName, Type baseType)
        {
            var assemblyName = new AssemblyName("WatchSizeStandIn" + Guid.NewGuid().ToString("N"));
            var assembly = AppDomain.CurrentDomain.DefineDynamicAssembly(assemblyName, AssemblyBuilderAccess.Run);
            var module = assembly.DefineDynamicModule(assemblyName.Name);
            var type = module.DefineType(fullName, TypeAttributes.Public | TypeAttributes.Class, baseType);
            type.DefineDefaultConstructor(MethodAttributes.Public);
            return Activator.CreateInstance(type.CreateType());
        }

        #endregion

        #region Listed types

        [Theory]
        [InlineData("Hello world!", "string, 12 characters")]
        [InlineData("x", "string, 1 character")]
        [InlineData("", "string, 0 characters")]
        public void AStringIsDescribedByItsLength(string value, string size)
        {
            Assert.Equal(size, WorkflowWatchSize.Describe(value, typeof(string)));
        }

        [Fact]
        public void AnArrayIsDescribedByItsElementTypeAndDimensions()
        {
            Assert.Equal("double[512]", WorkflowWatchSize.Describe(new double[512], typeof(double[])));
            Assert.Equal("byte[480, 640]", WorkflowWatchSize.Describe(new byte[480, 640], typeof(object)));
            Assert.Equal("int[1]", WorkflowWatchSize.Describe(new int[1], typeof(int[])));
            Assert.Equal("byte[4][]", WorkflowWatchSize.Describe(new byte[4][], typeof(byte[][])));
            Assert.Equal("Tuple<int, double>[0]", WorkflowWatchSize.Describe(new Tuple<int, double>[0], typeof(object)));
        }

        [Fact]
        public void AnImageIsDescribedByItsWidthHeightDepthAndChannels()
        {
            Assert.Equal(
                "1280 x 720, U8, 3 channels",
                WorkflowWatchSize.Describe(new IplImage(1280, 720, IplDepth.U8, 3), typeof(IplImage)));
            Assert.Equal(
                "640 x 480, F32, 1 channel",
                WorkflowWatchSize.Describe(new IplImage(640, 480, IplDepth.F32, 1), typeof(IplImage)));
        }

        [Fact]
        public void AMatrixIsDescribedByItsRowsColumnsDepthAndChannels()
        {
            Assert.Equal(
                "1 x 512, F32, 1 channel",
                WorkflowWatchSize.Describe(new Mat(1, 512, Depth.F32, 1), typeof(Mat)));
            Assert.Equal(
                "2 x 3, U8, 4 channels",
                WorkflowWatchSize.Describe(new Mat(2, 3, Depth.U8, 4), typeof(object)));
        }

        [Fact]
        public void AHarpMessageIsDescribedByItsTypeAddressPayloadTypeAndLength()
        {
            Assert.Equal(
                "Event, address 32, U8, 12 bytes",
                WorkflowWatchSize.Describe(new HarpMessage(MessageType.Event, 32, PayloadType.U8, new byte[12]), typeof(HarpMessage)));
            Assert.Equal(
                "Write, address 1, TimestampedU16, 1 byte",
                WorkflowWatchSize.Describe(new HarpMessage(MessageType.Write, 1, PayloadType.TimestampedU16, new byte[1]), typeof(HarpMessage)));
        }

        [Fact]
        public void ACollectionIsDescribedByItsItemCount()
        {
            Assert.Equal("3 items", WorkflowWatchSize.Describe(new List<int> { 1, 2, 3 }, typeof(List<int>)));
            Assert.Equal("1 item", WorkflowWatchSize.Describe(new Collection<string> { "a" }, typeof(object)));
            Assert.Equal("0 items", WorkflowWatchSize.Describe(new Queue(), typeof(Queue)));
        }

        [Fact]
        public void ASubclassOfAListedTypeIsDescribedAsThatType()
        {
            Assert.Equal(
                "320 x 240, U16, 2 channels",
                WorkflowWatchSize.Describe(new DerivedImage(320, 240, IplDepth.U16, 2), typeof(IplImage)));
            Assert.Equal(
                "8 x 8, F64, 1 channel",
                WorkflowWatchSize.Describe(new DerivedMat(8, 8, Depth.F64, 1), typeof(Mat)));
        }

        [Fact]
        public void NullIsDescribedAsNull()
        {
            Assert.Equal("null", WorkflowWatchSize.Describe(null, typeof(string)));
            Assert.Equal("null", WorkflowWatchSize.Describe(null, typeof(IplImage)));
        }

        #endregion

        #region Other types

        [Fact]
        public void AnUnlistedTypeEqualToTheDeclaredTypeHasNoDescription()
        {
            Assert.Null(WorkflowWatchSize.Describe(42, typeof(int)));
            Assert.Null(WorkflowWatchSize.Describe(new object(), typeof(object)));
            Assert.Null(WorkflowWatchSize.Describe(Tuple.Create(1, 2.0), typeof(Tuple<int, double>)));
        }

        [Fact]
        public void AnUnlistedTypeOtherThanTheDeclaredTypeIsDescribedByItsTypeName()
        {
            Assert.Equal("int", WorkflowWatchSize.Describe(42, typeof(object)));
            Assert.Equal("Tuple<int, double>", WorkflowWatchSize.Describe(Tuple.Create(1, 2.0), typeof(object)));
            Assert.Equal("Version", WorkflowWatchSize.Describe(new Version(1, 2), null));
        }

        [Fact]
        public void AListedTypeWhosePropertyThrowsFallsBackToItsTypeName()
        {
            var image = new ThrowingImage();

            Assert.Equal("ThrowingImage", WorkflowWatchSize.Describe(image, typeof(IplImage)));
            Assert.Null(WorkflowWatchSize.Describe(image, typeof(ThrowingImage)));
            Assert.Equal("ThrowingCollection", WorkflowWatchSize.Describe(new ThrowingCollection(), typeof(object)));
        }

        [Fact]
        public void AListedTypeWhichLacksAPropertyFallsBackToItsTypeName()
        {
            var message = CreateInstanceNamed("Bonsai.Harp.HarpMessage", typeof(HarpMessageWithoutBytes));
            var matrix = CreateInstanceNamed("OpenCV.Net.Mat", typeof(MatWithoutChannels));

            Assert.Equal("HarpMessage", WorkflowWatchSize.Describe(message, typeof(object)));
            Assert.Null(WorkflowWatchSize.Describe(message, message.GetType()));
            Assert.Equal("Mat", WorkflowWatchSize.Describe(matrix, typeof(object)));
        }

        [Fact]
        public void AHarpMessageWithoutBytesFallsBackToItsTypeName()
        {
            var message = new HarpMessage(MessageType.Read, 4, PayloadType.U8, null);

            Assert.Equal("HarpMessage", WorkflowWatchSize.Describe(message, typeof(object)));
        }

        [Fact]
        public void OnlyTheCountOfACollectionIsReadNeverItsItemsOrItsText()
        {
            var collection = new SpyCollection();

            Assert.Equal("2 items", WorkflowWatchSize.Describe(collection, typeof(SpyCollection)));
            Assert.False(collection.Touched);
        }

        [Fact]
        public void NumbersUseTheInvariantCultureWhateverTheCurrentCulture()
        {
            var culture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");

                Assert.Equal("double[1234567]", WorkflowWatchSize.Describe(new double[1234567], typeof(double[])));
                Assert.Equal("string, 1000 characters", WorkflowWatchSize.Describe(new string('a', 1000), typeof(string)));
                Assert.Equal(
                    "1920 x 1080, U8, 3 channels",
                    WorkflowWatchSize.Describe(new IplImage(1920, 1080, IplDepth.U8, 3), typeof(IplImage)));
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
            }
        }

        #endregion

        #region Subscription

        [Fact]
        public void AtMostOneValuePerSecondIsDescribed()
        {
            long now = 1000;
            var described = 0;
            var output = new Subject<IObservable<object>>();
            var first = new Subject<object>();
            var second = new Subject<object>();
            using (var subscription = new WorkflowWatchSizeSubscription(
                output,
                typeof(object),
                (value, declaredType) => "size " + (++described).ToString(CultureInfo.InvariantCulture),
                () => now))
            {
                output.OnNext(first);
                output.OnNext(second);

                first.OnNext(1);
                first.OnNext(2);
                second.OnNext(3);
                now += Stopwatch.Frequency - 1;
                first.OnNext(4);
                Assert.Equal(1, described);
                Assert.Equal("size 1", subscription.LastSize);

                now += 1;
                second.OnNext(5);
                first.OnNext(6);

                Assert.Equal(2, described);
                Assert.Equal("size 2", subscription.LastSize);
            }
        }

        [Fact]
        public void TheSubscriptionKeepsOnlyTheDescriptionOfTheValue()
        {
            var output = new Subject<IObservable<object>>();
            var values = new Subject<object>();
            using (var subscription = new WorkflowWatchSizeSubscription(output, typeof(object)))
            {
                output.OnNext(values);

                var emitted = Emit(values, 1000);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();

                Assert.False(emitted.IsAlive);
                Assert.Equal("byte[1000]", subscription.LastSize);
            }
        }

        /// <summary>
        /// Emits a new array, kept out of line so that no frame of the test refers to it after it
        /// returns, and returns a weak reference to it.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static WeakReference Emit(IObserver<object> observer, int length)
        {
            var value = new byte[length];
            observer.OnNext(value);
            return new WeakReference(value);
        }

        [Fact]
        public void ADescriptionWhichThrowsNeverReachesTheSequence()
        {
            long now = 0;
            var calls = 0;
            var output = new Subject<IObservable<object>>();
            var values = new Subject<object>();
            using (var subscription = new WorkflowWatchSizeSubscription(
                output,
                typeof(object),
                (value, declaredType) =>
                {
                    calls++;
                    throw new InvalidOperationException("The description failed.");
                },
                () => now))
            {
                output.OnNext(values);

                values.OnNext(1);
                now += Stopwatch.Frequency;
                values.OnNext(2);

                Assert.Equal(2, calls);
                Assert.Null(subscription.LastSize);
                Assert.True(values.HasObservers);
                Assert.Equal(1, subscription.SubscriptionCount);
            }
        }

        [Fact]
        public void ASlowDescriptionRunsOnceWhateverTheNumberOfValues()
        {
            var calls = 0;
            var output = new Subject<IObservable<object>>();
            var values = new Subject<object>();
            using (var subscription = new WorkflowWatchSizeSubscription(
                output,
                typeof(object),
                (value, declaredType) =>
                {
                    calls++;
                    Thread.Sleep(100);
                    return "slow";
                },
                Stopwatch.GetTimestamp))
            {
                output.OnNext(values);
                var elapsed = Stopwatch.StartNew();

                for (int i = 0; i < 200; i++)
                {
                    values.OnNext(i);
                }

                Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(1));
                Assert.Equal(1, calls);
                Assert.Equal("slow", subscription.LastSize);
            }
        }

        [Fact]
        public void DisposingTheSubscriptionReleasesEverySequenceAndKeepsTheLastSize()
        {
            var output = new Subject<IObservable<object>>();
            var first = new Subject<object>();
            var second = new Subject<object>();
            var subscription = new WorkflowWatchSizeSubscription(output, typeof(object));
            output.OnNext(first);
            output.OnNext(second);
            first.OnNext(new double[3]);
            Assert.Equal(2, subscription.SubscriptionCount);

            subscription.Dispose();

            Assert.False(output.HasObservers);
            Assert.False(first.HasObservers);
            Assert.False(second.HasObservers);
            Assert.Equal(0, subscription.SubscriptionCount);
            Assert.Equal("double[3]", subscription.LastSize);
        }

        [Fact]
        public void TheSubscriptionLetsGoOfAnInnerSequenceOnceItEnds()
        {
            var output = new Subject<IObservable<object>>();
            var completing = new Subject<object>();
            var failing = new Subject<object>();
            using (var subscription = new WorkflowWatchSizeSubscription(output, typeof(object)))
            {
                output.OnNext(completing);
                output.OnNext(failing);
                Assert.Equal(2, subscription.SubscriptionCount);

                completing.OnCompleted();
                failing.OnError(new InvalidOperationException());

                Assert.Equal(0, subscription.SubscriptionCount);
            }
        }

        #endregion

        /// <summary>An image whose width cannot be read.</summary>
        public sealed class ThrowingImage : IplImage
        {
            public ThrowingImage()
                : base(1, 1, IplDepth.U8, 1)
            {
            }

            public override int Width
            {
                get { throw new InvalidOperationException("The image has been released."); }
            }
        }

        /// <summary>A collection whose count cannot be read.</summary>
        public sealed class ThrowingCollection : ICollection
        {
            public int Count
            {
                get { throw new ObjectDisposedException("collection"); }
            }

            public object SyncRoot
            {
                get { return this; }
            }

            public bool IsSynchronized
            {
                get { return false; }
            }

            public void CopyTo(Array array, int index)
            {
            }

            public IEnumerator GetEnumerator()
            {
                return new object[0].GetEnumerator();
            }
        }

        /// <summary>A collection which records whether anything but its count was used.</summary>
        public sealed class SpyCollection : ICollection
        {
            public bool Touched { get; private set; }

            public int Count
            {
                get { return 2; }
            }

            public object SyncRoot
            {
                get
                {
                    Touched = true;
                    return this;
                }
            }

            public bool IsSynchronized
            {
                get
                {
                    Touched = true;
                    return false;
                }
            }

            public void CopyTo(Array array, int index)
            {
                Touched = true;
            }

            public IEnumerator GetEnumerator()
            {
                Touched = true;
                return new object[0].GetEnumerator();
            }

            public override string ToString()
            {
                Touched = true;
                return "spy";
            }
        }

        /// <summary>A subclass of the image stand-in.</summary>
        public sealed class DerivedImage : IplImage
        {
            public DerivedImage(int width, int height, IplDepth depth, int channels)
                : base(width, height, depth, channels)
            {
            }
        }

        /// <summary>A subclass of the matrix stand-in.</summary>
        public sealed class DerivedMat : Mat
        {
            public DerivedMat(int rows, int cols, Depth depth, int channels)
                : base(rows, cols, depth, channels)
            {
            }
        }
    }

    /// <summary>A Harp message without its bytes, given the listed name by a derived type.</summary>
    public class HarpMessageWithoutBytes
    {
        public MessageType MessageType
        {
            get { return MessageType.Event; }
        }

        public int Address
        {
            get { return 32; }
        }

        public PayloadType PayloadType
        {
            get { return PayloadType.U8; }
        }
    }

    /// <summary>A matrix without its channels, given the listed name by a derived type.</summary>
    public class MatWithoutChannels
    {
        public int Rows
        {
            get { return 1; }
        }

        public int Cols
        {
            get { return 2; }
        }

        public Depth Depth
        {
            get { return Depth.U8; }
        }
    }

    /// <summary>A source of arrays whose sequence the test provides.</summary>
    public sealed class TestArraySource : Source<double[]>
    {
        readonly Func<IObservable<double[]>> generate;

        public TestArraySource(Func<IObservable<double[]>> generate)
        {
            this.generate = generate;
        }

        public override IObservable<double[]> Generate()
        {
            return generate();
        }
    }

    /// <summary>A source of values of any type whose sequence the test provides.</summary>
    public sealed class TestObjectSource : Source<object>
    {
        readonly Func<IObservable<object>> generate;

        public TestObjectSource(Func<IObservable<object>> generate)
        {
            this.generate = generate;
        }

        public override IObservable<object> Generate()
        {
            return generate();
        }
    }
}

namespace OpenCV.Net
{
    using System;

    /// <summary>A stand-in for the OpenCV.Net image depth, with the same member names.</summary>
    public enum IplDepth
    {
        U8 = 8,
        U16 = 16,
        F32 = 32,
        F64 = 64
    }

    /// <summary>A stand-in for the OpenCV.Net matrix depth, with the same member names.</summary>
    public enum Depth
    {
        U8,
        S8,
        U16,
        S16,
        S32,
        F32,
        F64
    }

    /// <summary>
    /// A stand-in for the OpenCV.Net image, with the same full name and property names. Its text
    /// cannot be read, so a description which read it would fail.
    /// </summary>
    public class IplImage
    {
        public IplImage(int width, int height, IplDepth depth, int channels)
        {
            WidthValue = width;
            Height = height;
            Depth = depth;
            Channels = channels;
        }

        int WidthValue { get; }

        public virtual int Width
        {
            get { return WidthValue; }
        }

        public int Height { get; }

        public IplDepth Depth { get; }

        public int Channels { get; }

        public override string ToString()
        {
            throw new InvalidOperationException("The text of a value must never be read.");
        }
    }

    /// <summary>
    /// A stand-in for the OpenCV.Net matrix, with the same full name and property names. Its text
    /// cannot be read, so a description which read it would fail.
    /// </summary>
    public class Mat
    {
        public Mat(int rows, int cols, Depth depth, int channels)
        {
            Rows = rows;
            Cols = cols;
            Depth = depth;
            Channels = channels;
        }

        public int Rows { get; }

        public int Cols { get; }

        public Depth Depth { get; }

        public int Channels { get; }

        public override string ToString()
        {
            throw new InvalidOperationException("The text of a value must never be read.");
        }
    }
}

namespace Bonsai.Harp
{
    using System;

    /// <summary>A stand-in for the Harp message type, with the same member names.</summary>
    public enum MessageType
    {
        Read = 1,
        Write = 2,
        Event = 3
    }

    /// <summary>A stand-in for the Harp payload type, with the same member names.</summary>
    public enum PayloadType
    {
        U8 = 0x01,
        U16 = 0x02,
        Timestamp = 0x10,
        TimestampedU8 = Timestamp | U8,
        TimestampedU16 = Timestamp | U16
    }

    /// <summary>
    /// A stand-in for the Harp message, with the same full name and property names. Its text
    /// cannot be read, so a description which read it would fail.
    /// </summary>
    public class HarpMessage
    {
        public HarpMessage(MessageType messageType, int address, PayloadType payloadType, byte[] messageBytes)
        {
            MessageType = messageType;
            Address = address;
            PayloadType = payloadType;
            MessageBytes = messageBytes;
        }

        public MessageType MessageType { get; }

        public int Address { get; }

        public PayloadType PayloadType { get; }

        public byte[] MessageBytes { get; }

        public override string ToString()
        {
            throw new InvalidOperationException("The text of a value must never be read.");
        }
    }
}
