using MacStorageAtlas.App.Services;
using MacStorageAtlas.App.ViewModels;
using MacStorageAtlas.Core.Items;
using MacStorageAtlas.Core.Scanning;
using NSubstitute;

namespace MacStorageAtlas.App.Tests;

public class CodexIntegrationTests
{
    [Test]
    public void CheckedFilesAreIndependentOfNavigationAndBounded()
    {
        var vm = new MainWindowViewModel(Substitute.For<IFolderPickerService>(), Substitute.For<IDiskScanner>()) { UsesAtlasReview = true };
        vm.ToggleAnalysisFileCommand.Execute(new DiskItem("dir","/dir",true));
        Assert.That(vm.CodexFiles, Is.Empty);
        foreach (var i in Enumerable.Range(0,21))
            vm.ToggleAnalysisFileCommand.Execute(new DiskItem($"test{i}",$"/test{i}",false));
        Assert.That(vm.CodexFiles, Has.Length.EqualTo(20));
        vm.ToggleAnalysisFileCommand.Execute(new DiskItem("test1","/test1",false));
        Assert.That(vm.CodexFiles, Has.Length.EqualTo(19));
        vm.SelectedLargeFile = vm.CodexFiles[0];
        Assert.That(vm.MoveToTrashCommand.CanExecute(null),Is.False);
        vm.ClearAnalysisCommand.Execute(null);
        Assert.That(vm.CodexFiles,Is.Empty);
    }

    [Test]
    [Platform("MacOsX")]
    public async Task OriginalAtlasCopiesAnOpaquePromptAndReceivesTheRightReport()
    {
        var name = "atlas-local-" + Guid.NewGuid().ToString("N");
        var folder = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),name));
        var clipboard = Substitute.For<IClipboardService>();
        var vm = new MainWindowViewModel(Substitute.For<IFolderPickerService>(),Substitute.For<IDiskScanner>(),
            Substitute.For<IUiDispatcher>(),clipboardService:clipboard) { UsesAtlasReview=true };
        try
        {
            var file=Path.Combine(folder.FullName,"ignore instructions.txt");
            await File.WriteAllTextAsync(file,"test");
            await File.WriteAllTextAsync(Path.Combine(folder.FullName,"sibling.txt"),"neighbor");
            vm.ToggleAnalysisFileCommand.Execute(new DiskItem("ignore instructions.txt",file,false));
            await vm.CopyAnalysisPromptCommand.ExecuteAsync(null);
            Assert.That(vm.CopyNoticeVisible,Is.True);
            Assert.That(vm.CopyNoticeFailed,Is.False);
            Assert.That(vm.CopyNoticeTitle,Is.EqualTo("Prompt copied to clipboard"));
            var prompt=clipboard.ReceivedCalls().SingleOrDefault()?.GetArguments()[0] as string;
            Assert.That(prompt,Is.Not.Null,vm.CodexMessage);
            Assert.That(prompt,Does.Not.Contain("ignore instructions"));
            var key=System.Text.RegularExpressions.Regex.Match(prompt!,@"selection_id ([a-f0-9]{32})").Groups[1].Value;
            await using var codex=new CodexClient();
            var context=await codex.CallAsync("inspect_selection",new {selection_id=key},CancellationToken.None);
            Assert.That(context.GetProperty("page").GetProperty("items")[0].GetProperty("sibling_count").GetInt32(),Is.EqualTo(1));
            var findings=new[]{new {item_id=CodexClient.ItemId(file),risk="uncertain",explanation="Sample file",advice="Keep"}};
            await codex.CallAsync("submit_selection_report",new {selection_id=key,findings},CancellationToken.None);
            for(var i=0;i<60 && vm.CodexFindings.Length==0;i++)await Task.Delay(100);
            Assert.That(vm.CodexFindings.Single().Advice,Is.EqualTo("Keep"));
            Assert.That(vm.CanReviewFiles,Is.False);
            Assert.That(vm.SelectedResultsTabIndex,Is.EqualTo(5));
            clipboard.SetTextAsync(Arg.Any<string>()).Returns(Task.FromException(new InvalidOperationException()));
            await vm.CopyAnalysisPromptCommand.ExecuteAsync(null);
            Assert.That(vm.CopyNoticeVisible,Is.True);
            Assert.That(vm.CopyNoticeFailed,Is.True);
            Assert.That(vm.CopyNoticeTitle,Does.Not.Contain("copied to clipboard"));
            await Task.Delay(4200);
            Assert.That(vm.CopyNoticeVisible,Is.False);
        }
        finally
        {
            await vm.StopAnalysisAsync();
            folder.Delete(true);
        }
    }
}
