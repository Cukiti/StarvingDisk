using System.Collections.Generic;
using CommunityToolkit.Mvvm.Messaging.Messages;
using StarvingDisk.ViewModels;

namespace StarvingDisk.Messages;

public sealed record InventoryRefreshRequestedMessage;

/// <summary>
/// Solicita la lista completa de archivos actual al MainViewModel.
/// </summary>
public class RequestFilesMessage : RequestMessage<List<FileItemViewModel>>
{
}

public class ActionProgressMessage
{
    public double ProgressValue { get; }
    public string BusyText { get; }

    public ActionProgressMessage(double progressValue, string busyText)
    {
        ProgressValue = progressValue;
        BusyText = busyText;
    }
}

public class ActionStartedMessage
{
    public string BusyText { get; }
    public string BusyTrustText { get; }

    public ActionStartedMessage(string busyText, string busyTrustText)
    {
        BusyText = busyText;
        BusyTrustText = busyTrustText;
    }
}

public class ActionCompletedMessage
{
    public bool Cancelled { get; }
    public int SuccessCount { get; }
    public int FailedCount { get; }
    public List<FileItemViewModel> ProcessedItems { get; }
    public string StatusText { get; }
    public string SummaryText { get; }
    public bool WasSafeBatch { get; }
    public bool HasErrors { get; }
    public string? TrayTooltip { get; }
    public string? BalloonTitle { get; }
    public string? BalloonText { get; }

    public ActionCompletedMessage(
        bool cancelled,
        int successCount,
        int failedCount,
        List<FileItemViewModel> processedItems,
        string statusText,
        string summaryText,
        bool wasSafeBatch,
        bool hasErrors,
        string? trayTooltip = null,
        string? balloonTitle = null,
        string? balloonText = null)
    {
        Cancelled = cancelled;
        SuccessCount = successCount;
        FailedCount = failedCount;
        ProcessedItems = processedItems;
        StatusText = statusText;
        SummaryText = summaryText;
        WasSafeBatch = wasSafeBatch;
        HasErrors = hasErrors;
        TrayTooltip = trayTooltip;
        BalloonTitle = balloonTitle;
        BalloonText = balloonText;
    }
}
