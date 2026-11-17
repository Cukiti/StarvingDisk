import re

file_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\MainWindow.xaml"
with open(file_path, "r", encoding="utf-8") as f:
    content = f.read()

# Replace bindings to properties
content = content.replace('Binding UndoCount', 'Binding ActionVM.UndoCount')
content = content.replace('Binding UndoBadgeText', 'Binding ActionVM.UndoBadgeText')
content = content.replace('Binding UndoToolTip', 'Binding ActionVM.UndoToolTip')

# Replace bindings to commands
content = content.replace('Command="{Binding OrganizeFolderCommand}"', 'Command="{Binding ActionVM.OrganizeFolderCommand}"')
content = content.replace('Command="{Binding EmptyTrashCommand}"', 'Command="{Binding ActionVM.EmptyTrashCommand}"')
content = content.replace('Command="{Binding ApplySafeCommand}"', 'Command="{Binding ActionVM.ApplySafeCommand}"')
content = content.replace('Command="{Binding DryRunSafeCommand}"', 'Command="{Binding ActionVM.DryRunSafeCommand}"')
content = content.replace('Command="{Binding ApplySelectedCommand}"', 'Command="{Binding ActionVM.ApplySelectedCommand}"')
content = content.replace('Command="{Binding UndoCommand}"', 'Command="{Binding ActionVM.UndoCommand}"')

# Same for input bindings (KeyBindings)
content = content.replace('Command="{Binding OrganizeFolderCommand}"', 'Command="{Binding ActionVM.OrganizeFolderCommand}"') # handled above
# Are there any other forms of bindings?
# Command="{Binding ViewModel.UndoCommand, RelativeSource={RelativeSource AncestorType=Window}}" ?
# Wait, usually it's just Command="{Binding UndoCommand}"
# Let's do a wider replace for `UndoCommand}` just in case
content = re.sub(r'Binding\s+UndoCommand', 'Binding ActionVM.UndoCommand', content)
content = re.sub(r'Binding\s+OrganizeFolderCommand', 'Binding ActionVM.OrganizeFolderCommand', content)
content = re.sub(r'Binding\s+EmptyTrashCommand', 'Binding ActionVM.EmptyTrashCommand', content)
content = re.sub(r'Binding\s+ApplySafeCommand', 'Binding ActionVM.ApplySafeCommand', content)
content = re.sub(r'Binding\s+DryRunSafeCommand', 'Binding ActionVM.DryRunSafeCommand', content)
content = re.sub(r'Binding\s+ApplySelectedCommand', 'Binding ActionVM.ApplySelectedCommand', content)

with open(file_path, "w", encoding="utf-8") as f:
    f.write(content)
