import re

# 1. Fix ActionViewModel.cs
avm_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\ViewModels\ActionViewModel.cs"
with open(avm_path, 'r', encoding='utf-8') as f:
    avm_content = f.read()

avm_content = avm_content.replace('statusOverride:', 'statusText:')
avm_content = avm_content.replace('summaryOverride:', 'summaryText:')

with open(avm_path, 'w', encoding='utf-8') as f:
    f.write(avm_content)


# 2. Fix MainViewModel.cs Cancel command
mvm_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\ViewModels\MainViewModel.cs"
with open(mvm_path, 'r', encoding='utf-8') as f:
    mvm_content = f.read()

mvm_content = re.sub(r'if \(ActionVM\.CancelActionCommand\.CanExecute\(null\)\)\s*ActionVM\.CancelActionCommand\.Execute\(null\);', 'ActionVM.CancelActions();', mvm_content)
mvm_content = mvm_content.replace('ActionVM.CancelActionCommand?.Execute(null);', 'ActionVM.CancelActions();')

with open(mvm_path, 'w', encoding='utf-8') as f:
    f.write(mvm_content)


# 3. Fix MainWindow.xaml.cs OrganizeFolderCommand
mw_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\MainWindow.xaml.cs"
with open(mw_path, 'r', encoding='utf-8') as f:
    mw_content = f.read()

mw_content = mw_content.replace('ViewModel.OrganizeFolderCommand', 'ViewModel.ActionVM.OrganizeFolderCommand')

with open(mw_path, 'w', encoding='utf-8') as f:
    f.write(mw_content)
