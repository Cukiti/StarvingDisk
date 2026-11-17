import re

file_path = r"C:\Users\ander\source\repos\StarvingDisk\StarvingDisk\ViewModels\MainViewModel.cs"
with open(file_path, "r", encoding="utf-8") as f:
    code = f.read()

# To trace which line has the issue, we can iterate character by character.
# We will keep track of line numbers.
lines = code.splitlines()

in_string = False
in_interp = False
in_char = False
in_line_comment = False
in_block_comment = False

count = 0
line_counts = []

for idx, line in enumerate(lines):
    in_line_comment = False
    i = 0
    while i < len(line):
        c = line[i]
        nxt = line[i+1] if i+1 < len(line) else ''
        
        if in_block_comment:
            if c == '*' and nxt == '/':
                in_block_comment = False
                i += 1
        elif in_line_comment:
            break
        elif in_string:
            if c == '\\':
                i += 1
            elif c == '"':
                in_string = False
        elif in_char:
            if c == '\\':
                i += 1
            elif c == "'":
                in_char = False
        else:
            if c == '/' and nxt == '*':
                in_block_comment = True
                i += 1
            elif c == '/' and nxt == '/':
                in_line_comment = True
                break
            elif c == '"':
                in_string = True
            elif c == "'":
                in_char = True
            elif c == '{':
                count += 1
            elif c == '}':
                count -= 1
        i += 1
        
    line_counts.append(count)
    if count < 1 and idx > 20:
        print(f"Brace count dropped below 1 at line {idx+1}: {line}")
        break

for i in range(len(lines)):
    if 'public void' in lines[i] or 'private void' in lines[i] or '[RelayCommand]' in lines[i]:
        prev_count = line_counts[i-1] if i > 0 else 0
        if prev_count != 1:
            print(f"Line {i+1} has anomalous preceding brace count {prev_count}: {lines[i].strip()}")
