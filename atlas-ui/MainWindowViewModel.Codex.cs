using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MacStorageAtlas.App.Services;
using MacStorageAtlas.Core.Items;

namespace MacStorageAtlas.App.ViewModels;

public sealed record CodexFinding(string Path, string Risk, string Explanation, string Advice, string Policy, string Id);

public partial class MainWindowViewModel
{
    private readonly CodexClient _codex = new();
    private CancellationTokenSource _analysisLifetime = new();
    private string _analysisScan = "";
    private string _analysisTicket = "";
    private string _analysisPrompt = "";
    private const int CodexTabIndex = 5;
    public bool UsesAtlasReview { get; init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CodexCount))]
    private DiskItem[] _codexFiles = [];

    [ObservableProperty]
    private string _codexMessage = "Check files in Largest files or add a file from the tree or treemap.";

    [ObservableProperty]
    private CodexFinding[] _codexFindings = [];

    [ObservableProperty]
    private bool _codexIdle = true;

    [ObservableProperty]
    private bool _canCheckCopies;

    [ObservableProperty]
    private bool _canReviewFiles;

    public string CodexCount => $"{CodexFiles.Length} / 20 checked";

    [ObservableProperty]
    private bool _copyNoticeVisible;

    [ObservableProperty]
    private bool _copyNoticeFailed;

    [ObservableProperty]
    private string _copyNoticeTitle = "";

    [ObservableProperty]
    private string _copyNoticeHint = "";

    private int _noticeVersion;

    private async Task ShowCopyNoticeAsync(bool failed)
    {
        var version = ++_noticeVersion;
        CopyNoticeFailed = failed;
        CopyNoticeTitle = failed ? "Couldn’t confirm the copy" : "Prompt copied to clipboard";
        CopyNoticeHint = failed ? "Try copying the prompt again." : "Press ⌘V in Codex to paste it.";
        CopyNoticeVisible = true;
        await Task.Delay(TimeSpan.FromSeconds(4));
        if (version == _noticeVersion) CopyNoticeVisible = false;
    }

    private void InvalidateAnalysis()
    {
        CopyNoticeVisible = false;
        _analysisLifetime.Cancel();
        _analysisLifetime.Dispose();
        _analysisLifetime = new();
        _analysisPrompt = "";
        _analysisTicket = "";
        _analysisScan = "";
        CodexFindings = [];
        CanCheckCopies = false;
        CanReviewFiles = false;
        CodexIdle = true;
    }

    [RelayCommand]
    private void ClearAnalysis()
    {
        InvalidateAnalysis();
        CodexFiles = [];
        CodexMessage = "Check files in Largest files or add a file from the tree or treemap.";
    }

    [RelayCommand]
    private void ToggleAnalysisFile(DiskItem? item)
    {
        if (!CodexIdle || item is null || item.IsDirectory) return;
        var remove = CodexFiles.Any(x => x.Path == item.Path);
        if (!remove && CodexFiles.Length >= 20)
        {
            CodexMessage = "Twenty files selected. Remove one to add another.";
            SelectedResultsTabIndex = CodexTabIndex;
            return;
        }
        InvalidateAnalysis();
        CodexFiles = remove ? CodexFiles.Where(x => x.Path != item.Path).ToArray() : [..CodexFiles, item];
        CodexMessage = "Copy the prompt and send it to Codex. It can inspect selected and nearby file metadata.";
    }

    [RelayCommand]
    private void ToggleSelectedAnalysis()
    {
        ToggleAnalysisFile(SelectedItem);
        SelectedResultsTabIndex = CodexTabIndex;
    }

    [RelayCommand]
    private async Task CopyAnalysisPromptAsync()
    {
        if (!CodexIdle || IsScanning) return;
        CopyNoticeVisible = false;
        SelectedResultsTabIndex = CodexTabIndex;
        if (CodexFiles.Length == 0)
        {
            if (HasCleanupBasketItems)
            {
                var files = CleanupBasketItems.Select(x => x.Item).ToArray();
                if (files.Any(f => f.IsDirectory) || files.Length > 20)
                {
                    CodexMessage = "Choose up to 20 individual files. Folders cannot be submitted.";
                    return;
                }
                CodexFiles = files;
            }
            else if (SelectedItem is { IsDirectory: false } file) CodexFiles = [file];
            else
            {
                CodexMessage = "Select an individual file or check rows under Largest files first.";
                return;
            }
        }
        var ct = _analysisLifetime.Token;
        CodexIdle = false;
        try
        {
            if (_analysisPrompt.Length == 0)
            {
                CodexMessage = "Checking selected files and indexing their immediate folders…";
                var selection = await _codex.PrepareAsync(CodexFiles, ct);
                ct.ThrowIfCancellationRequested();
                _analysisScan = selection.Scan;
                _analysisTicket = selection.Ticket;
                _analysisPrompt = selection.Prompt;
            }
            try
            {
                if (_clipboardService is AvaloniaClipboardService clipboard)
                    await clipboard.SetVerifiedPromptAsync(_analysisPrompt);
                else
                    await _clipboardService.SetTextAsync(_analysisPrompt);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                CodexMessage = "Clipboard copy could not be verified. Try copying again.";
                _ = ShowCopyNoticeAsync(true);
                return;
            }
            ct.ThrowIfCancellationRequested();
            _ = ShowCopyNoticeAsync(false);
            CodexMessage = "Prompt copied. Paste it into a fresh Codex chat and send. The report will appear here.";
            if (CodexFindings.Length == 0) _ = WaitForReportAsync(_analysisTicket, ct);
        }
        catch (Exception ex) { ShowAnalysisError(ex, ct); }
        finally { if (!ct.IsCancellationRequested) CodexIdle = true; }
    }

    private string _polling = "";

    private async Task WaitForReportAsync(string ticket, CancellationToken ct)
    {
        if (_polling == ticket) return;
        _polling = ticket;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var result = await _codex.CallAsync("get_selection_report", new {selection_id=ticket},ct);
                var findings = result.GetProperty("findings");
                if (findings.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    var rows = new System.Collections.Generic.List<CodexFinding>();
                    foreach (var r in findings.EnumerateArray())
                    {
                        var id = r.GetProperty("item_id").GetString()!;
                        if (!CodexFiles.Any(f => CodexClient.ItemId(f.Path) == id)) throw new InvalidOperationException("Selection mismatch. Rescan first.");
                        var item = await _codex.CallAsync("inspect_path",new {scan_id=_analysisScan,item_id=id},ct);
                        rows.Add(new(item.GetProperty("path").GetString()!,r.GetProperty("risk").GetString()!,
                            r.GetProperty("explanation").GetString()!,r.GetProperty("advice").GetString()!,
                            item.GetProperty("review_policy").GetString()!,id));
                    }
                    ct.ThrowIfCancellationRequested();
                    CodexFindings = rows.ToArray();
                    CanCheckCopies = rows.Any(x => x.Risk == "low" && x.Policy.StartsWith("Requires", StringComparison.Ordinal));
                    CanReviewFiles = rows.Any(x => x.Risk == "low" && x.Policy != "Advice only");
                    CodexMessage = "Report received. Only eligible low-risk files can open in Atlas Review.";
                    return;
                }
                await Task.Delay(2500,ct);
            }
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested) _analysisPrompt = "";
            ShowAnalysisError(ex,ct);
        }
        finally { if (_polling == ticket) _polling = ""; }
    }

    private void ShowAnalysisError(Exception ex, CancellationToken ct)
    {
        if (!ct.IsCancellationRequested)
            CodexMessage = ex is InvalidOperationException ? ex.Message : "Could not connect to Atlas MCP. Check file access and the installed server, then retry.";
    }

    [RelayCommand]
    private async Task CompareAnalysisFilesAsync()
    {
        if (!CodexIdle || !CanCheckCopies) return;
        var ct = _analysisLifetime.Token;
        CodexIdle = false;
        try
        {
            CodexMessage = "Comparing local contents in the selected parent folders…";
            await _codex.CallAsync("find_duplicates",new {scan_id=_analysisScan,allow_content_reads=true},ct);
            if (!ct.IsCancellationRequested) CodexMessage = "Comparison complete. Atlas protects a retained copy of each group.";
        }
        catch(Exception ex) {ShowAnalysisError(ex,ct);}
        finally {if(!ct.IsCancellationRequested)CodexIdle=true;}
    }

    [RelayCommand]
    private async Task ReviewAnalysisFilesAsync()
    {
        if (!CodexIdle || !CanReviewFiles) return;
        var ct = _analysisLifetime.Token;
        CodexIdle = false;
        try
        {
            var ids=CodexFindings.Where(x=>x.Risk=="low" && x.Policy!="Advice only").Select(x=>x.Id).ToArray();
            var plan=await _codex.CallAsync("preview_cleanup",new {scan_id=_analysisScan,candidate_ids=ids},ct);
            if(plan.GetProperty("plan_id").GetString() is not {} token)
            {
                CodexMessage="No eligible files. Compare Downloads duplicates first. Changed or protected files stay in place.";
                return;
            }
            ct.ThrowIfCancellationRequested();
            var job=await _codex.CallAsync("request_trash_review",new {plan_id=token},ct);
            var jobId=job.GetProperty("job_id").GetString();
            while(true)
            {
                var receipt=await _codex.CallAsync("get_cleanup_status",new {job_id=jobId},ct);
                ct.ThrowIfCancellationRequested();
                var state=receipt.GetProperty("state").GetString();
                if(state is not ("pending" or "reviewing" or "moving"))
                {
                    var moved=receipt.GetProperty("moved").GetInt32();
                    var uncertain=receipt.GetProperty("uncertain").GetInt32();
                    if(moved+uncertain>0) ClearAnalysis();
                    CodexMessage=$"Review {state}. {moved} moved, {uncertain} uncertain. Check Finder’s Bin for Put Back. Rescan to refresh.";
                    return;
                }
                CodexMessage="Choose files in Atlas Review. Only its final button can move them.";
                await Task.Delay(500,ct);
            }
        }
        catch(Exception ex){ShowAnalysisError(ex,ct);}
        finally{if(!ct.IsCancellationRequested)CodexIdle=true;}
    }

    internal async Task StopAnalysisAsync()
    {
        _analysisLifetime.Cancel();
        await _codex.DisposeAsync();
    }
}
