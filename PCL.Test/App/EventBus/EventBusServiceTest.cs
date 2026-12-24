using System;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App.EventBus;

namespace PCL.Test.App.EventBus;

[TestClass]
[DoNotParallelize]
public class EventBusServiceTest
{
    private readonly string _channel = "test-" + Guid.NewGuid();

    [TestInitialize]
    public void RegisterChannel()
    {
        Assert.IsTrue(EventBusService.AddChannel(_channel));
    }

    [TestCleanup]
    public void RemoveChannel()
    {
        EventBusService.RemoveChannel(_channel);
    }

    private record MyEvent(Guid Id, string Name, int Value) : EventDataBase(Id, Name);

    [TestMethod]
    public async Task Publish_Calls_Delegate_Handler()
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sub = EventBusService.Subscribe<MyEvent>(
            _channel,
            ev =>
        {
            tcs.TrySetResult(ev.Value == 42);
            return Task.CompletedTask;
        });

        await EventBusService.PublishAsync(_channel, new MyEvent(Guid.NewGuid(), "x", 42));

        Assert.IsTrue(
            await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken));
    }

    private class HandlerObject : IEventHandler<MyEvent>
    {
        private readonly TaskCompletionSource<MyEvent> _tcs;
        public HandlerObject(TaskCompletionSource<MyEvent> tcs) => _tcs = tcs;
        public void Dispose() { }
        public Task HandleEventAsync(MyEvent eventData)
        {
            _tcs.TrySetResult(eventData);
            return _tcs.Task;
        }
    }

    [TestMethod]
    public async Task Publish_Calls_IEventHandler_Instance()
    {
        var tcs = new TaskCompletionSource<MyEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new HandlerObject(tcs);
        using var sub = EventBusService.Subscribe(_channel, handler);

        await EventBusService.PublishAsync(_channel, new MyEvent(Guid.NewGuid(), "y", 7));

        Assert.AreEqual(
            7,
            (await tcs.Task.WaitAsync(
                TimeSpan.FromSeconds(5),
                TestContext.CancellationToken)).Value);
    }

    [TestMethod]
    public async Task Unsubscribe_Prevents_Handler_Call()
    {
        var calls = 0;
        using var sub = EventBusService.Subscribe<MyEvent>(
            _channel,
            _ =>
        {
            calls++;
            return Task.CompletedTask;
        });

        var data = new MyEvent(Guid.NewGuid(), "z", 1);
        await EventBusService.PublishAsync(_channel, data);
        Assert.AreEqual(1, calls);
        sub.Dispose();
        await EventBusService.PublishAsync(_channel, data);
        Assert.AreEqual(1, calls);
    }

    public TestContext TestContext { get; set; }
}
