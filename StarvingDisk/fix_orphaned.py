import re

file_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\ViewModels\MainViewModel.cs"
with open(file_path, "r", encoding="utf-8") as f:
    lines = f.readlines()

# delete lines 1100 to 1118 (inclusive). Line 1100 is index 1099, Line 1118 is index 1117.
# To be safe, I'll find "bool complete," up to the next closing brace.

start_idx = -1
end_idx = -1

for i, line in enumerate(lines):
    if "bool complete," in line:
        start_idx = i
    if start_idx != -1 and line.strip() == "}":
        end_idx = i
        break

if start_idx != -1 and end_idx != -1:
    del lines[start_idx:end_idx+1]

with open(file_path, "w", encoding="utf-8") as f:
    f.writelines(lines)
