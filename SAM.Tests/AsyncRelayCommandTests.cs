using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SAM.Core.ViewModels;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// What happens to a fault in an asynchronous command's handler once
    /// <see cref="AsyncRelayCommand.Execute"/> -- the fire-and-forget entry point every button
    /// and shortcut goes through -- has returned.
    /// </summary>
    /// <remarks>
    /// It used to be observed and dropped, so a command that threw simply appeared to do
    /// nothing. It is now handed back to the synchronization context the command was invoked on:
    /// in the shells that is the dispatcher, where the crash guard reports it.
    /// </remarks>
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class AsyncRelayCommandTests
    {
        /// <summary>
        /// A single-threaded context a test pumps by hand, recording whatever the work posted to
        /// it throws -- the part a dispatcher would hand to its unhandled-exception handler.
        /// </summary>
        private sealed class PumpedContext : SynchronizationContext
        {
            private readonly Queue<(SendOrPostCallback Callback, object State)> _Queue = new();

            public readonly List<Exception> Faults = new();

            public int PostCount;

            public override void Post(SendOrPostCallback d, object state)
            {
                lock (this._Queue)
                {
                    this._Queue.Enqueue((d, state));
                    this.PostCount++;
                }
            }

            public void Pump()
            {
                while (true)
                {
                    (SendOrPostCallback Callback, object State) item;
                    lock (this._Queue)
                    {
                        if (this._Queue.Count == 0)
                        {
                            return;
                        }
                        item = this._Queue.Dequeue();
                    }

                    var previous = Current;
                    SetSynchronizationContext(this);
                    try
                    {
                        item.Callback(item.State);
                    }
                    catch (Exception e)
                    {
                        this.Faults.Add(e);
                    }
                    finally
                    {
                        SetSynchronizationContext(previous);
                    }
                }
            }
        }

        private static void WithContext(SynchronizationContext context, Action body)
        {
            var previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(context);
            try
            {
                body();
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previous);
            }
        }

        [Fact]
        public void AFaultIsHandedBackToTheContextTheCommandWasInvokedOn()
        {
            var context = new PumpedContext();
            var command = new AsyncRelayCommand(() => throw new InvalidOperationException("boom"));

            WithContext(context, () => command.Execute(null));
            context.Pump();

            var fault = Assert.IsType<InvalidOperationException>(Assert.Single(context.Faults));
            Assert.Equal("boom", fault.Message);
            Assert.False(command.IsRunning);
        }

        [Fact]
        public async Task AFaultAfterAnAwaitIsHandedBackToo()
        {
            var context = new PumpedContext();
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var command = new AsyncRelayCommand(async () =>
            {
                await gate.Task.ConfigureAwait(false);
                throw new FormatException("late");
            });

            WithContext(context, () => command.Execute(null));
            context.Pump();
            Assert.Empty(context.Faults);

            gate.SetResult(true);
            for (var i = 0; i < 500 && context.Faults.Count == 0; i++)
            {
                await Task.Delay(10);
                context.Pump();
            }

            Assert.IsType<FormatException>(Assert.Single(context.Faults));
        }

        [Fact]
        public void ASuccessfulRunReportsNothing()
        {
            var context = new PumpedContext();
            var ran = false;
            var command = new AsyncRelayCommand(() =>
            {
                ran = true;
                return Task.CompletedTask;
            });

            WithContext(context, () => command.Execute(null));
            context.Pump();

            Assert.True(ran);
            Assert.Equal(0, context.PostCount);
            Assert.False(command.IsRunning);
        }

        [Fact]
        public void ACancelledRunIsNotReportedAsAFault()
        {
            var context = new PumpedContext();
            var command = new AsyncRelayCommand(() => Task.FromCanceled(new CancellationToken(true)));

            WithContext(context, () => command.Execute(null));
            context.Pump();

            Assert.Empty(context.Faults);
            Assert.False(command.IsRunning);
        }

        [Fact]
        public void WithNoContextToReportToAFaultIsObservedRatherThanThrown()
        {
            var command = new AsyncRelayCommand(() => throw new InvalidOperationException("nowhere to go"));

            WithContext(null, () => command.Execute(null));

            Assert.False(command.IsRunning);
            Assert.True(command.CanExecute(null));
        }

        [Fact]
        public async Task TheCommandIsAvailableAgainAfterAFault()
        {
            var command = new AsyncRelayCommand(() => throw new InvalidOperationException());
            var changes = 0;
            command.CanExecuteChanged += (_, _) => changes++;

            await Assert.ThrowsAsync<InvalidOperationException>(() => command.ExecuteAsync(null));

            Assert.False(command.IsRunning);
            Assert.True(command.CanExecute(null));
            Assert.Equal(2, changes);
        }

        [Fact]
        public async Task ASecondExecutionWhileTheFirstIsRunningIsIgnored()
        {
            var gate = new TaskCompletionSource<bool>();
            var runs = 0;
            var command = new AsyncRelayCommand(async () =>
            {
                runs++;
                await gate.Task;
            });

            var first = command.ExecuteAsync(null);
            Assert.True(command.IsRunning);
            Assert.False(command.CanExecute(null));

            await command.ExecuteAsync(null);
            Assert.Equal(1, runs);

            gate.SetResult(true);
            await first;
            Assert.False(command.IsRunning);
        }
    }
}
