import re

# 1. Fix MainWindow.xaml.cs
mw_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\MainWindow.xaml.cs"
with open(mw_path, 'r', encoding='utf-8') as f:
    mw_content = f.read()
mw_content = mw_content.replace('_vm.OrganizeFolderCommand', '_vm.ActionVM.OrganizeFolderCommand')
with open(mw_path, 'w', encoding='utf-8') as f:
    f.write(mw_content)


# 2. Fix MainViewModel.cs
mvm_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\ViewModels\MainViewModel.cs"
with open(mvm_path, 'r', encoding='utf-8') as f:
    mvm_content = f.read()

# Add missing using StarvingDisk.Messages;
if 'using StarvingDisk.Messages;' not in mvm_content:
    mvm_content = 'using StarvingDisk.Messages;\n' + mvm_content

# Fix CancelCommand -> CancelActionCommand
mvm_content = mvm_content.replace('ActionVM.CancelCommand', 'ActionVM.CancelActionCommand')

# Fix CS4014 missing await for RunCustomActionAsync
mvm_content = mvm_content.replace('ActionVM.RunCustomActionAsync(selected, folderName);', '_ = ActionVM.RunCustomActionAsync(selected, folderName);')

with open(mvm_path, 'w', encoding='utf-8') as f:
    f.write(mvm_content)


# 3. Fix ActionViewModel.cs
avm_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\ViewModels\ActionViewModel.cs"
with open(avm_path, 'r', encoding='utf-8') as f:
    avm_content = f.read()
# Fix ActionCompletedMessage statusOverride
avm_content = re.sub(r'new ActionCompletedMessage\(\s*success:\s*(.*?),\s*statusOverride:\s*(.*?)\s*\)', r'new ActionCompletedMessage(\1) { StatusOverride = \2 }', avm_content)
with open(avm_path, 'w', encoding='utf-8') as f:
    f.write(avm_content)


# 4. Check ActionMessages.cs to ensure properties exist
msg_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\Messages\ActionMessages.cs"
with open(msg_path, 'r', encoding='utf-8') as f:
    msg_content = f.read()
if 'public string? StatusOverride' not in msg_content:
    msg_content = msg_content.replace('public bool Success { get; }', 'public bool Success { get; }\n    public string? StatusOverride { get; set; }')
    with open(msg_path, 'w', encoding='utf-8') as f:
        f.write(msg_content)

