import re

file_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\ViewModels\ActionViewModel.cs"
with open(file_path, "r", encoding="utf-8") as f:
    content = f.read()

method = """
    public async Task RunCustomActionAsync(List<FileItemViewModel> items, string folderName)
    {
        await RunActionsAsync(items, false, $"Organizados en «{folderName}». Ctrl+Z deshace · 100% local.");
    }
"""

if 'RunCustomActionAsync' not in content:
    content = content.replace('private async Task RunActionsAsync', method + '\n    private async Task RunActionsAsync')

with open(file_path, "w", encoding="utf-8") as f:
    f.write(content)
