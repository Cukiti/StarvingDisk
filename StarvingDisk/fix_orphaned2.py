import re

file_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\ViewModels\MainViewModel.cs"
with open(file_path, "r", encoding="utf-8") as f:
    lines = f.readlines()

# First, uncomment everything that was commented
for i in range(len(lines)):
    if lines[i].startswith('// '):
        lines[i] = lines[i][3:]

# Now delete the orphaned blocks from line 369 to 472 (inclusive).
# In python, that's indices 368 to 472.
del lines[368:472]

with open(file_path, "w", encoding="utf-8") as f:
    f.writelines(lines)
