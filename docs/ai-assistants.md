# AI assistants (MCP)

BamCam can let an AI assistant work with the drawing that is open in its window, over the
[Model Context Protocol](https://modelcontextprotocol.io) (MCP). For example: *"Draw a plate 80 × 50 with four 5 mm
holes, cut it out of 10 mm aluminium with a 6 mm end mill and holding tabs, and show me the result."*

**Check everything yourself.** An assistant can choose a wrong depth, feed or tool, and it still looks plausible. Look at
the toolpaths and the 3D simulation, and check the zero point, tools, feeds and clamps before you run the G-code.

## Switching it on

1. In BamCam: **Tools ▸ Options ▸ AI Assistants ▸ Allow AI Assistants (MCP)**. It is off by default. The message window
   then shows the command to enter, and the status bar an AI field.
2. Enter this command in the assistant as a local MCP server: the program with the option `--mcp`.

Claude Code:

```bash
claude mcp add bamcam -- "C:\path\to\BamCam.exe" --mcp
```

Assistants with a configuration file, such as Claude Desktop (backslashes are doubled in it):

```json
{ "mcpServers": { "bamcam": { "command": "C:\\path\\to\\BamCam.exe", "args": ["--mcp"] } } }
```

Quit Claude Desktop completely before you edit its file (*Settings ▸ Developer* shows where it is): it reads the file only
when it starts, and while it runs it may write the file itself and drop your entry. If the file has content already, add
only the `mcpServers` part.

**Trying it:** with BamCam open, ask the assistant *"Which drawing is open in BamCam?"* The AI field in the status bar then
shows the name of the assistant instead of *waiting*. If it does not, look at *Settings ▸ Developer* in Claude Desktop for an
error of `bamcam`, and check the path of the program.

`BamCam --mcp` opens no window: it only connects the assistant with the running BamCam. So BamCam must be running; it may
be closed and started again meanwhile. With several BamCam windows the assistant works in the one started first.

## What the assistant can do

| Without asking | After you have agreed |
|---|---|
| read the drawing, objects, operations, tools and messages | draw, change, move, copy and delete objects |
| see a picture of the drawing area | add, change, order and delete machining operations |
| generate toolpaths and read their warnings and times | set the stock, tools and styles of the drawing or a part |
| read the G-code as text, select objects | |

- BamCam asks **once per connection** before the first change. A click on the AI field in the status bar changes the
  answer or switches the connection off.
- Each change is **one undo step** (`Ctrl+Z`) and is named in the message window.
- Objects on **locked layers** stay as they are.
- It **cannot** open or save drawings, write G-code files, choose the post processor, or set custom G-code,
  scripts and NC files. It sees which post processor is in use.

## Privacy

The connection stays on this computer and is open only to programs of your user account; no network port is opened. What
the assistant reads (dimensions, names, pictures, G-code) goes to the provider of the assistant, unless its model runs on
your computer. Of the file only the name is passed on, not its folder; messages in the message window can contain paths.
