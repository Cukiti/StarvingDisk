import re
import sys

file_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\ViewModels\MainViewModel.cs"
with open(file_path, "r", encoding="utf-8") as f:
    content = f.read()

# Fix CanExecute notification in NotifyActionCommands
content = re.sub(r'(ApplySelectedCommand|ApplySafeCommand|DryRunSafeCommand|UndoCommand|OrganizeDocumentsCommand|OrganizeFolderCommand)\.NotifyCanExecuteChanged\(\);', r'ActionVM.\1?.NotifyCanExecuteChanged();', content)
content = content.replace('ActionVM.OrganizeDocumentsCommand?.NotifyCanExecuteChanged();', '')

# Fix _actionCts in CancelScan
content = content.replace('_actionCts?.Cancel();', 'if (ActionVM.CancelCommand.CanExecute(null)) ActionVM.CancelCommand.Execute(null);')

# Fix RunActionsAsync in CreateFolderAndMove
content = re.sub(r'_\s*=\s*RunActionsAsync\(.*?successExtra:.*?\);',
r'ActionVM.RunCustomActionAsync(selected, folderName);', content, flags=re.DOTALL)

with open(file_path, "w", encoding="utf-8") as f:
    f.write(content)
