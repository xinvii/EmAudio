using System;
using System.Threading;
using Windows.Foundation;

/// <summary>Waits for operations of the Windows Runtime. Only for background threads.</summary>
static class Runtime
{
    /// <summary>Waits until an operation has ended and returns its result, or throws what went wrong.</summary>
    public static T Wait<T>(IAsyncOperation<T> operation, int seconds = 10)
    {
        WaitForEnd(operation, seconds);
        return operation.GetResults();
    }

    public static void Wait(IAsyncAction action, int seconds = 10)
    {
        WaitForEnd(action, seconds);
        action.GetResults();
    }

    // "await" would need an assembly that the build doesn't have. Asking now and then does as well here.
    static void WaitForEnd(IAsyncInfo operation, int seconds)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (operation.Status == AsyncStatus.Started)
        {
            if (DateTime.UtcNow > end)
            {
                operation.Cancel();
                throw new TimeoutException(UiLanguage.Text("Windows 没有响应。", "Windows didn't respond."));
            }
            Thread.Sleep(15);
        }
    }
}
