using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Bonsai.Expressions;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Represents a counter of the watch notifications sent by one
    /// <see cref="InspectBuilder.Watch"/> sequence, together with the most recent error reported
    /// by the nodes which share that sequence.
    /// </summary>
    /// <remarks>
    /// Notifications arrive synchronously on whatever thread the node emits on, inside the running
    /// workflow, where an exception thrown by an observer becomes an error in the workflow. Every
    /// observer callback in this class therefore catches every exception, takes no lock, never
    /// blocks, and allocates nothing for a value notification. Counts are kept with
    /// <see cref="Interlocked"/> operations. Only the watch and error channels are subscribed, so
    /// no value flowing through the workflow is ever seen here. The counter is created, read and
    /// disposed on the UI thread only.
    /// </remarks>
    sealed class WorkflowWatchCounter : IDisposable
    {
        /// <summary>
        /// The shortest time between two readings, in seconds, for the rate to be measured
        /// between them rather than since listening began.
        /// </summary>
        const double MinRateInterval = 0.2;

        /// <summary>
        /// The time, in seconds, within which a value must have arrived for a node with active
        /// subscriptions to be notifying rather than active.
        /// </summary>
        const double NotifyingInterval = 1.0;

        /// <summary>
        /// The list of inner subscriptions held while none are active.
        /// </summary>
        static readonly NotificationObserver[] NoSubscriptions = new NotificationObserver[0];

        /// <summary>
        /// The list of inner subscriptions which marks the counter as disposed. Its identity,
        /// not its contents, is what matters.
        /// </summary>
        static readonly NotificationObserver[] DisposedSubscriptions = new NotificationObserver[0];

        /// <summary>
        /// The <see cref="Stopwatch"/> timestamp at which listening began.
        /// </summary>
        readonly long listeningStart;

        /// <summary>
        /// The subscriptions to the error sequences of the nodes which share this counter.
        /// </summary>
        readonly List<IDisposable> errorSubscriptions = new List<IDisposable>();

        /// <summary>
        /// The subscription to the outer watch sequence.
        /// </summary>
        IDisposable watchSubscription;

        /// <summary>
        /// The observers of the inner sequences which are still subscribed. The array is never
        /// changed in place. It is replaced with <see cref="Interlocked.CompareExchange{T}"/>.
        /// </summary>
        NotificationObserver[] subscriptions = NoSubscriptions;

        /// <summary>
        /// The number of <see cref="WatchNotification.Subscribe"/> notifications.
        /// </summary>
        long subscribeCount;

        /// <summary>
        /// The number of <see cref="WatchNotification.OnNext"/> notifications.
        /// </summary>
        long onNextCount;

        /// <summary>
        /// The number of <see cref="WatchNotification.OnError"/> notifications.
        /// </summary>
        long onErrorCount;

        /// <summary>
        /// The number of <see cref="WatchNotification.OnCompleted"/> notifications.
        /// </summary>
        long onCompletedCount;

        /// <summary>
        /// The number of <see cref="WatchNotification.Unsubscribe"/> notifications.
        /// </summary>
        long unsubscribeCount;

        /// <summary>
        /// The <see cref="Stopwatch"/> timestamp of the most recent value notification, or zero
        /// when no value has arrived.
        /// </summary>
        long lastValueTimestamp;

        /// <summary>
        /// The kind of the most recent termination, stored as a <see cref="WorkflowWatchStatus"/>
        /// value, or <see cref="WorkflowWatchStatus.Ready"/> when no subscription has terminated.
        /// </summary>
        int lastTermination = (int)WorkflowWatchStatus.Ready;

        /// <summary>
        /// The type name and message of the most recent error, or <see langword="null"/>.
        /// </summary>
        ErrorText lastError;

        /// <summary>
        /// The <see cref="Stopwatch"/> timestamp of the reading the rate was last measured from.
        /// </summary>
        long sampleTimestamp;

        /// <summary>
        /// The number of value notifications at the reading the rate was last measured from.
        /// </summary>
        long sampleCount;

        /// <summary>
        /// A value indicating whether the counter has been disposed.
        /// </summary>
        bool disposed;

        /// <summary>
        /// Initializes a new instance of the <see cref="WorkflowWatchCounter"/> class and
        /// subscribes it to the specified watch sequence.
        /// </summary>
        /// <param name="watch">
        /// The watch sequence of a node, which emits one inner sequence of notifications per
        /// subscription made to the node.
        /// </param>
        /// <param name="listeningStart">
        /// The <see cref="Stopwatch"/> timestamp at which listening began, from which the mean
        /// rate is measured.
        /// </param>
        public WorkflowWatchCounter(IObservable<IObservable<WatchNotification>> watch, long listeningStart)
        {
            if (watch == null)
            {
                throw new ArgumentNullException(nameof(watch));
            }

            this.listeningStart = listeningStart;
            sampleTimestamp = listeningStart;
            try
            {
                watchSubscription = watch.Subscribe(new WatchObserver(this));
            }
            catch
            {
                // a replayed inner sequence may already be subscribed when the outer one fails
                Dispose();
                throw;
            }
        }

        /// <summary>
        /// Gets the number of inner sequences the counter is still subscribed to.
        /// </summary>
        public int SubscriptionCount
        {
            get { return Volatile.Read(ref subscriptions).Length; }
        }

        /// <summary>
        /// Subscribes the counter to the error sequence of a node which shares its watch sequence,
        /// keeping the type name and message of the most recent error.
        /// </summary>
        /// <param name="errors">The error sequence of the node.</param>
        public void AddErrors(IObservable<Exception> errors)
        {
            if (errors == null)
            {
                throw new ArgumentNullException(nameof(errors));
            }

            if (disposed)
            {
                throw new ObjectDisposedException(nameof(WorkflowWatchCounter));
            }

            errorSubscriptions.Add(errors.Subscribe(new ErrorObserver(this)));
        }

        /// <summary>
        /// Reads the counts, the status and the rate of the watch sequence at the specified time.
        /// </summary>
        /// <param name="timestamp">The <see cref="Stopwatch"/> timestamp of the reading.</param>
        /// <param name="final">
        /// <see langword="true"/> for the final reading of a run, whose rate is the mean since
        /// listening began, or <see langword="false"/> for a reading taken while it runs.
        /// </param>
        /// <returns>The values read.</returns>
        public Snapshot Read(long timestamp, bool final)
        {
            // Unsubscribe is read first, so a subscription which comes and goes while the counts
            // are read shows as active rather than as a negative number of subscriptions.
            var unsubscribe = Interlocked.Read(ref unsubscribeCount);
            var onError = Interlocked.Read(ref onErrorCount);
            var onCompleted = Interlocked.Read(ref onCompletedCount);
            var onNext = Interlocked.Read(ref onNextCount);
            var subscribe = Interlocked.Read(ref subscribeCount);
            var lastValue = Interlocked.Read(ref lastValueTimestamp);
            var termination = (WorkflowWatchStatus)Volatile.Read(ref lastTermination);
            var error = Volatile.Read(ref lastError);

            WorkflowWatchStatus status;
            if (subscribe - unsubscribe > 0)
            {
                status = lastValue != 0 && timestamp - lastValue < NotifyingInterval * Stopwatch.Frequency
                    ? WorkflowWatchStatus.Notifying
                    : WorkflowWatchStatus.Active;
            }
            else status = termination;

            double rate;
            var sampleElapsed = timestamp - sampleTimestamp;
            if (!final && sampleElapsed >= MinRateInterval * Stopwatch.Frequency)
            {
                rate = (onNext - sampleCount) * (double)Stopwatch.Frequency / sampleElapsed;
                sampleTimestamp = timestamp;
                sampleCount = onNext;
            }
            else
            {
                var listeningElapsed = timestamp - listeningStart;
                rate = listeningElapsed > 0 ? onNext * (double)Stopwatch.Frequency / listeningElapsed : 0;
            }

            var timeSinceLastValue = lastValue != 0
                ? GetElapsedTime(lastValue, timestamp)
                : default(TimeSpan?);
            return new Snapshot(
                status,
                subscribe,
                onNext,
                onError,
                onCompleted,
                unsubscribe,
                rate,
                timeSinceLastValue,
                error != null ? error.TypeName : null,
                error != null ? error.Message : null);
        }

        /// <summary>
        /// Returns the time elapsed between two <see cref="Stopwatch"/> timestamps, or zero when
        /// the end comes before the start.
        /// </summary>
        /// <param name="start">The timestamp at the start of the interval.</param>
        /// <param name="end">The timestamp at the end of the interval.</param>
        /// <returns>The time elapsed between the two timestamps.</returns>
        public static TimeSpan GetElapsedTime(long start, long end)
        {
            var elapsed = end - start;
            if (elapsed <= 0)
            {
                return TimeSpan.Zero;
            }

            return TimeSpan.FromTicks((long)(elapsed * ((double)TimeSpan.TicksPerSecond / Stopwatch.Frequency)));
        }

        /// <summary>
        /// Subscribes the counter to one inner sequence of notifications. Called from the outer
        /// observer, on whatever thread the node is subscribed on.
        /// </summary>
        /// <param name="notifications">The inner sequence of one subscription to the node.</param>
        void SubscribeNotifications(IObservable<WatchNotification> notifications)
        {
            var observer = new NotificationObserver(this);
            observer.Subscription = notifications.Subscribe(observer);
            if (!TryAdd(observer))
            {
                // the counter was disposed while the inner sequence was being subscribed
                observer.Subscription.Dispose();
                return;
            }

            // The inner sequence may have ended before it was added, as a sequence which was
            // already over when the counter subscribed does, and is then removed again here.
            if (observer.Unsubscribed)
            {
                Remove(observer);
            }
        }

        /// <summary>
        /// Counts one notification of an inner sequence. Called from the inner observer, on
        /// whatever thread the node emits on, so it allocates nothing and takes no lock.
        /// </summary>
        /// <param name="observer">The observer of the inner sequence.</param>
        /// <param name="notification">The notification to count.</param>
        void Count(NotificationObserver observer, WatchNotification notification)
        {
            switch (notification)
            {
                case WatchNotification.Subscribe:
                    Interlocked.Increment(ref subscribeCount);
                    break;
                case WatchNotification.OnNext:
                    Interlocked.Increment(ref onNextCount);
                    Interlocked.Exchange(ref lastValueTimestamp, Stopwatch.GetTimestamp());
                    break;
                case WatchNotification.OnError:
                    observer.Terminated = true;
                    Interlocked.Exchange(ref lastTermination, (int)WorkflowWatchStatus.Error);
                    Interlocked.Increment(ref onErrorCount);
                    break;
                case WatchNotification.OnCompleted:
                    observer.Terminated = true;
                    Interlocked.Exchange(ref lastTermination, (int)WorkflowWatchStatus.Completed);
                    Interlocked.Increment(ref onCompletedCount);
                    break;
                case WatchNotification.Unsubscribe:
                    // The termination is recorded before the count, so a reading which sees the
                    // subscription end also sees how it ended.
                    if (!observer.Terminated)
                    {
                        Interlocked.Exchange(ref lastTermination, (int)WorkflowWatchStatus.Canceled);
                    }

                    Interlocked.Increment(ref unsubscribeCount);
                    observer.Unsubscribed = true;
                    Remove(observer);
                    break;
            }
        }

        /// <summary>
        /// Keeps the type name and message of an error reported by a node. Called on whatever
        /// thread the node emits on.
        /// </summary>
        /// <param name="error">The error reported by the node.</param>
        void SetError(Exception error)
        {
            if (error != null)
            {
                Volatile.Write(ref lastError, new ErrorText(error.GetType().Name, error.Message));
            }
        }

        /// <summary>
        /// Adds the observer of an inner sequence to the subscriptions, unless the counter has
        /// been disposed.
        /// </summary>
        /// <param name="observer">The observer to add.</param>
        /// <returns>
        /// <see langword="true"/> if the observer was added, or <see langword="false"/> if the
        /// counter has been disposed.
        /// </returns>
        bool TryAdd(NotificationObserver observer)
        {
            while (true)
            {
                var current = Volatile.Read(ref subscriptions);
                if (current == DisposedSubscriptions)
                {
                    return false;
                }

                var next = new NotificationObserver[current.Length + 1];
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
        void Remove(NotificationObserver observer)
        {
            while (true)
            {
                var current = Volatile.Read(ref subscriptions);
                var index = Array.IndexOf(current, observer);
                if (index < 0)
                {
                    return;
                }

                NotificationObserver[] next;
                if (current.Length == 1)
                {
                    next = NoSubscriptions;
                }
                else
                {
                    next = new NotificationObserver[current.Length - 1];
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
        /// Releases every subscription the counter holds: the outer watch sequence, every inner
        /// sequence still subscribed, and every error sequence.
        /// </summary>
        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            DisposeSubscription(watchSubscription);
            watchSubscription = null;
            foreach (var subscription in errorSubscriptions)
            {
                DisposeSubscription(subscription);
            }

            errorSubscriptions.Clear();
            var current = Interlocked.Exchange(ref subscriptions, DisposedSubscriptions);
            foreach (var observer in current)
            {
                DisposeSubscription(observer.Subscription);
            }
        }

        /// <summary>
        /// Disposes one subscription. A failure is traced rather than thrown, because the counter
        /// is disposed from editor event handlers and the remaining subscriptions must still be
        /// released.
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
        /// Represents the values read from a counter at one moment.
        /// </summary>
        public sealed class Snapshot
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="Snapshot"/> class with the specified
            /// values.
            /// </summary>
            /// <param name="status">The watch status of the node.</param>
            /// <param name="subscribeCount">The number of subscribe notifications.</param>
            /// <param name="onNextCount">The number of value notifications.</param>
            /// <param name="onErrorCount">The number of error notifications.</param>
            /// <param name="onCompletedCount">The number of completion notifications.</param>
            /// <param name="unsubscribeCount">The number of unsubscribe notifications.</param>
            /// <param name="rate">The rate of value notifications, in values per second.</param>
            /// <param name="timeSinceLastValue">
            /// The time since the most recent value notification, or <see langword="null"/> when
            /// no value has arrived.
            /// </param>
            /// <param name="errorType">
            /// The type name of the most recent error, or <see langword="null"/> when there was none.
            /// </param>
            /// <param name="errorMessage">
            /// The message of the most recent error, or <see langword="null"/> when there was none.
            /// </param>
            public Snapshot(
                WorkflowWatchStatus status,
                long subscribeCount,
                long onNextCount,
                long onErrorCount,
                long onCompletedCount,
                long unsubscribeCount,
                double rate,
                TimeSpan? timeSinceLastValue,
                string errorType,
                string errorMessage)
            {
                Status = status;
                SubscribeCount = subscribeCount;
                OnNextCount = onNextCount;
                OnErrorCount = onErrorCount;
                OnCompletedCount = onCompletedCount;
                UnsubscribeCount = unsubscribeCount;
                Rate = rate;
                TimeSinceLastValue = timeSinceLastValue;
                ErrorType = errorType;
                ErrorMessage = errorMessage;
            }

            /// <summary>
            /// Gets the watch status of the node.
            /// </summary>
            public WorkflowWatchStatus Status { get; }

            /// <summary>
            /// Gets the number of subscribe notifications.
            /// </summary>
            public long SubscribeCount { get; }

            /// <summary>
            /// Gets the number of value notifications.
            /// </summary>
            public long OnNextCount { get; }

            /// <summary>
            /// Gets the number of error notifications.
            /// </summary>
            public long OnErrorCount { get; }

            /// <summary>
            /// Gets the number of completion notifications.
            /// </summary>
            public long OnCompletedCount { get; }

            /// <summary>
            /// Gets the number of unsubscribe notifications.
            /// </summary>
            public long UnsubscribeCount { get; }

            /// <summary>
            /// Gets the rate of value notifications, in values per second.
            /// </summary>
            public double Rate { get; }

            /// <summary>
            /// Gets the time since the most recent value notification, or <see langword="null"/>
            /// when no value has arrived.
            /// </summary>
            public TimeSpan? TimeSinceLastValue { get; }

            /// <summary>
            /// Gets the type name of the most recent error, or <see langword="null"/> when there
            /// was none.
            /// </summary>
            public string ErrorType { get; }

            /// <summary>
            /// Gets the message of the most recent error, or <see langword="null"/> when there
            /// was none.
            /// </summary>
            public string ErrorMessage { get; }
        }

        /// <summary>
        /// Represents the type name and message of an error, kept as strings so that the
        /// exception itself, and whatever it refers to, is not kept alive.
        /// </summary>
        sealed class ErrorText
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="ErrorText"/> class.
            /// </summary>
            /// <param name="typeName">The name of the exception type.</param>
            /// <param name="message">The exception message.</param>
            public ErrorText(string typeName, string message)
            {
                TypeName = typeName;
                Message = message;
            }

            /// <summary>
            /// Gets the name of the exception type.
            /// </summary>
            public string TypeName { get; }

            /// <summary>
            /// Gets the exception message.
            /// </summary>
            public string Message { get; }
        }

        /// <summary>
        /// Represents the observer of the outer watch sequence, which subscribes the counter to
        /// each inner sequence as it arrives.
        /// </summary>
        sealed class WatchObserver : IObserver<IObservable<WatchNotification>>
        {
            /// <summary>
            /// The counter this observer reports to.
            /// </summary>
            readonly WorkflowWatchCounter counter;

            /// <summary>
            /// Initializes a new instance of the <see cref="WatchObserver"/> class.
            /// </summary>
            /// <param name="owner">The counter this observer reports to.</param>
            public WatchObserver(WorkflowWatchCounter owner)
            {
                counter = owner;
            }

            /// <summary>
            /// Subscribes the counter to a new inner sequence. Never throws.
            /// </summary>
            /// <param name="value">The inner sequence of one subscription to the node.</param>
            public void OnNext(IObservable<WatchNotification> value)
            {
                try
                {
                    if (value != null)
                    {
                        counter.SubscribeNotifications(value);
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
        /// Represents the observer of one inner sequence of watch notifications, which counts
        /// them on the counter.
        /// </summary>
        sealed class NotificationObserver : IObserver<WatchNotification>
        {
            /// <summary>
            /// The counter this observer reports to.
            /// </summary>
            readonly WorkflowWatchCounter counter;

            /// <summary>
            /// The subscription to the inner sequence.
            /// </summary>
            volatile IDisposable subscription;

            /// <summary>
            /// A value indicating whether the inner sequence has sent its last notification.
            /// </summary>
            volatile bool unsubscribed;

            /// <summary>
            /// Initializes a new instance of the <see cref="NotificationObserver"/> class.
            /// </summary>
            /// <param name="owner">The counter this observer reports to.</param>
            public NotificationObserver(WorkflowWatchCounter owner)
            {
                counter = owner;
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
            /// Gets or sets a value indicating whether the inner sequence has sent an error or a
            /// completion notification. Notifications of one inner sequence arrive one at a
            /// time, so only that sequence reads and writes this value.
            /// </summary>
            public bool Terminated { get; set; }

            /// <summary>
            /// Gets or sets a value indicating whether the inner sequence has sent its last
            /// notification.
            /// </summary>
            public bool Unsubscribed
            {
                get { return unsubscribed; }
                set { unsubscribed = value; }
            }

            /// <summary>
            /// Counts one watch notification. Never throws, takes no lock and allocates nothing.
            /// </summary>
            /// <param name="value">The watch notification.</param>
            public void OnNext(WatchNotification value)
            {
                try
                {
                    counter.Count(this, value);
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
                    unsubscribed = true;
                    counter.Remove(this);
                }
                catch
                {
                    // An exception thrown here would become an error in the user's workflow.
                }
            }
        }

        /// <summary>
        /// Represents the observer of the error sequence of a node, which keeps the type name and
        /// message of the most recent error on the counter.
        /// </summary>
        sealed class ErrorObserver : IObserver<Exception>
        {
            /// <summary>
            /// The counter this observer reports to.
            /// </summary>
            readonly WorkflowWatchCounter counter;

            /// <summary>
            /// Initializes a new instance of the <see cref="ErrorObserver"/> class.
            /// </summary>
            /// <param name="owner">The counter this observer reports to.</param>
            public ErrorObserver(WorkflowWatchCounter owner)
            {
                counter = owner;
            }

            /// <summary>
            /// Keeps the type name and message of an error reported by the node. Never throws.
            /// </summary>
            /// <param name="value">The error reported by the node.</param>
            public void OnNext(Exception value)
            {
                try
                {
                    counter.SetError(value);
                }
                catch
                {
                    // An exception thrown here would become an error in the user's workflow.
                }
            }

            /// <summary>
            /// Ignores the end of the error sequence. Never throws.
            /// </summary>
            /// <param name="error">The error which ended the sequence.</param>
            public void OnError(Exception error)
            {
            }

            /// <summary>
            /// Ignores the end of the error sequence. Never throws.
            /// </summary>
            public void OnCompleted()
            {
            }
        }
    }
}
