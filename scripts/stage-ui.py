from pathlib import Path
import shutil
root=Path('.atlas-ui')
source=Path('upstream')
overlay=Path('atlas-ui')
root.mkdir(exist_ok=True)
for name in ('Directory.Build.props','global.json','MacStorageAtlas.slnx','LICENSE'):
 shutil.copy2(source/name,root/name)
for name in ('src','tests','tools','openspec'):
 shutil.copytree(source/name,root/name,dirs_exist_ok=True,ignore=shutil.ignore_patterns('obj','bin'))
change=root/'openspec/changes/add-codex-analysis'
shutil.copytree(overlay,change,dirs_exist_ok=True,ignore=shutil.ignore_patterns('*.cs','*.axaml','*.plist'))
app=root/'src/MacStorageAtlas.App'
for sub,name in [('Services','CodexClient'),('ViewModels','MainWindowViewModel.Codex'),('Converters','CodexChecked')]:
 shutil.copy2(overlay/(name+'.cs'),app/sub/(name+'.cs'))
def replace(file,old,new):
 p=app/file
 s=p.read_text()
 assert s.count(old)==1,(file,old)
 p.write_text(s.replace(old,new))
replace('MacStorageAtlas.App.csproj','<PackageReference Include="Avalonia"','<PackageReference Include="ModelContextProtocol" Version="2.5.0" />\n    <PackageReference Include="Avalonia"')
for f in ['JsonSettingsService','ScanHistoryStoreLocation']:
 replace('Services/'+f+'.cs','applicationData, "MacStorageAtlas",','applicationData, "AtlasMCP", "OriginalUI",')
replace('App.axaml.cs','new AvaloniaFolderRescanConfirmationService(mainWindow));','''new AvaloniaFolderRescanConfirmationService(mainWindow)) { UsesAtlasReview = true };
            mainWindow.Closed += async (_, _) => await ((MainWindowViewModel)mainWindow.DataContext!).StopAnalysisAsync();''')
vm='ViewModels/MainWindowViewModel.cs'
for method in ['CanMoveToTrash','CanRunCleanupBasketOperation']:
 replace(vm,'private bool '+method+'() =>','private bool '+method+'() => !UsesAtlasReview &&')
replace(vm,'private void ClearCleanupBasketForResultReplacement()\n    {','private void ClearCleanupBasketForResultReplacement()\n    {\n        ClearAnalysis();')
view=app/'Views/MainWindow.axaml'
s=view.read_text()
s=s.replace('<Separator x:Name="FolderActionsGroup"/>','''<MenuItem Header="Add or remove from Codex analysis" AutomationProperties.Name="Toggle Codex analysis" Command="{Binding ToggleSelectedAnalysisCommand}" IsVisible="{Binding !IsSelectedItemDirectory}"/>
            <Separator x:Name="FolderActionsGroup"/>''')
s=s.replace('</TabControl>',(overlay/'CodexTab.axaml').read_text()+'</TabControl>')
s=s.replace('<Button Classes="danger"\n                                AutomationProperties.Name="Review basket"', '''<Button Content="Copy prompt for analysis" ToolTip.Tip="Use checked files, otherwise the basket or selected file. Shares an ID for local Codex metadata analysis." Command="{Binding CopyAnalysisPromptCommand}" IsEnabled="{Binding CodexIdle}"/>
                        <Button Classes="danger" IsVisible="{Binding !UsesAtlasReview}"
                                AutomationProperties.Name="Review basket"''')
for action in ('Move','Copy'):
 s=s.replace('<Button Command="{Binding '+action+'CleanupBasketToLocationCommand}"','<Button IsVisible="{Binding !UsesAtlasReview}" Command="{Binding '+action+'CleanupBasketToLocationCommand}"')
a=s.index('<TabItem Header="Largest files">')
b=s.index('<TabItem Header="Duplicates">')
part=s[a:b]
part=part[:part.index('<TextBlock DockPanel.Dock="Bottom"')]+'''<WrapPanel DockPanel.Dock="Bottom" ItemSpacing="8" LineSpacing="4" Margin="0,8,0,0" IsEnabled="{Binding CodexIdle}">
                                        <Button Content="Copy prompt for analysis" Command="{Binding CopyAnalysisPromptCommand}"/>
                                        <TextBlock Classes="caption" VerticalAlignment="Center" Text="{Binding CodexCount}"/>
                                        <Button Content="Clear" Command="{Binding ClearAnalysisCommand}"/>
                                    </WrapPanel>
                                    '''+part[part.index('<TextBlock DockPanel.Dock="Top"'):]
part=part.replace('<Grid ColumnDefinitions="*,Auto" ColumnSpacing="16">','''<Grid ColumnDefinitions="*,Auto,Auto" ColumnSpacing="10">
                                                    <CheckBox Grid.Column="2" VerticalAlignment="Center" ToolTip.Tip="Include in Codex analysis"
                                                              AutomationProperties.Name="{Binding Name}"
                                                              Command="{Binding $parent[Window].((vm:MainWindowViewModel)DataContext).ToggleAnalysisFileCommand}"
                                                              CommandParameter="{Binding .}">
                                                        <CheckBox.IsChecked>
                                                            <MultiBinding Mode="OneWay" Converter="{x:Static conv:CodexChecked.Instance}">
                                                                <Binding Path="."/>
                                                                <Binding Path="$parent[Window].((vm:MainWindowViewModel)DataContext).CodexFiles"/>
                                                            </MultiBinding>
                                                        </CheckBox.IsChecked>
                                                    </CheckBox>''')
assert 'CodexChecked' in part
view.write_text(s[:a]+part+s[b:])
tests=root/'tests/MacStorageAtlas.App.Tests'
shutil.copy2(overlay/'CodexIntegrationTests.cs',tests/'CodexIntegrationTests.cs')
menu=tests/'MainWindowItemContextMenuTests.cs'
menu.write_text(menu.read_text().replace('            "FolderActionsGroup",','            "{Binding ToggleSelectedAnalysisCommand}",\n            "FolderActionsGroup",',1))
replace('Views/MainWindow.axaml','        </Panel>\n    </DockPanel>\n</Window>',(overlay/'CopyNotice.axaml').read_text()+'        </Panel>\n    </DockPanel>\n</Window>')
replace('Services/AvaloniaClipboardService.cs','    public Task SetTextAsync(string text)', '''    public async Task SetVerifiedPromptAsync(string text)
    {
        var clipboard = topLevel.Clipboard ?? throw new System.InvalidOperationException();
        await clipboard.SetTextAsync(text);
        if (!string.Equals(await clipboard.TryGetTextAsync(), text, System.StringComparison.Ordinal))
            throw new System.InvalidOperationException();
    }

    public Task SetTextAsync(string text)''')
