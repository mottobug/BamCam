# Video tutorials

The video tutorials on the [website](https://mottobug.github.io/BamCam/#tutorials) are made from the scripts in this
folder: BamCam plays a script in its window and records itself (the mouse pointer, clicks, keys pressed, value prompts
and captions are drawn over the window), the captions are spoken by a synthetic voice (see
[The voice](#the-voice)) and ffmpeg makes the video. The website build (`.github/workflows/pages.yml`) records every script in English and German
on each change of the scripts and after each release, so the videos always show the current program; they are not
kept in the repository.

## A script

One step per line; `#` starts a comment. Coordinates are drawing coordinates in mm.

| Step | Does |
|---|---|
| `title de: Titel \| en: Title` | The title in the list of tutorials |
| `order 1` | Where it goes in that list (smaller first; scripts without it come after the others) |
| `size 1280 720`, `fps 25` | Size of the video, pictures per second |
| `pace 1.4` | Slower than the plain timings (waits, pointer moves, typing) |
| `voice de: de_DE-thorsten-medium \| en: en_US-lessac-medium` | The Piper voice (else the first one of the language), for captions without a ready sound file |
| `open file.cb` | Opens a drawing (relative to the script) |
| `caption de: Text \| en: Text` | Shows and speaks a caption; the steps after it start when it has been spoken |
| `say de: Text \| en: Text` | Speaks the next caption with this text instead of the shown one. Without it the caption is spoken with units and formulas written out (`6 mm` → "6 Millimeter" / "6 millimeters", `d1 / 4` → "d 1 geteilt durch 4" / "d 1 divided by 4", `M16x2` → "M 16 mal 2" / "M 16 by 2") |
| `wait 1.5` | Seconds as it is (in real time: toolpaths and the simulation go on meanwhile) |
| `sketch` | Starts a new sketch |
| `button Rectangle` | Moves to the button whose tooltip starts with this text (translated into the language of the video) and clicks it; in the sketch mode the sketch bar first, with a window of values open its buttons (`button ▶` turns the page of the print window) |
| `press Yes` | Clicks the button with this text (translated) in a question BamCam asks |
| `quick Line` | In the sketch mode, after `key Space`: moves to the button of the quick menu whose tooltip starts with this text (translated) and clicks it; the menu, a popup of its own, is drawn into the video |
| `move x,y`, `click x,y` | Moves the pointer to (and clicks) a drawing coordinate; the tool sees the pointer move (rubber bands, dimension previews) |
| `drag x,y > x,y` | Presses at the first drawing coordinate, moves to the second and releases there (e.g. the number of a dimension) |
| `doubleclick x,y` | Double-clicks at a drawing coordinate: opens the object there (a sketch in the sketch mode), or in a sketch a dimension to change it (its value from an `answer` before) |
| `key H` | Presses a key (`H`, `Escape`, `Enter`, ...); right after `tree`, `key Delete` deletes that entry of the drawing tree |
| `answer 12` | Answers the next value prompt, typed visibly; put it **before** the click that opens the prompt |
| `menu Edit > Select All` | Opens a menu of the menu bar and clicks an entry (submenus with more `>`); the menus are drawn over the window. The texts in English, translated into the language of the video; for entries of plugins, which BamCam does not translate: `menu de: Bearbeiten > Bögen entfernen \| en: Edit > Remove Arcs` |
| `file Band.nc` | The file the next file dialog of a plugin, or File ▸ Insert File, chooses, its name typed visibly. To open (`ICommandContext.AskOpenFile`): in the recording's folder (e.g. the G-code written by `gcode`), else next to the script. To save (`AskSaveFile`): the name in the recording's folder (without a `file` step the suggested name). Put it **before** the step that opens the dialog |
| `show Band_wrapped.nc` | Shows a text file as `gcode` shows the G-code (in the recording's folder, else next to the script); `close` hides it |
| `save part.cb` | Saves the drawing as it is now into the recording's folder (not seen in the video), e.g. to keep it as an example |
| `zoom` | Zoom to fit |
| `value Width 160` | Sets a field of the open window of values (the window of a plugin, e.g. the boxes plugin, or the print window): the name of the property, then the value (true / false for a check box) |
| `page 0.3,0.7 2.5` | Goes near a place of the page in the print window (0 to 1 from its left and top edge), here 2.5 times as large; `page` alone shows the whole page again |
| `ok` | Closes the open window of values with OK; the print window then writes its PDF into the recording's folder and opens no viewer |
| `grid on` | Shows the grid of the drawing (a recording starts without it: it reaches far beyond the drawing); `grid off` hides it again |
| `property ToolDiameter 6` | Sets a property of what the properties show (the name of the property in the code): scrolls to its row, types the value and enters it; a choice by the name of its value in the code (`property MoldHalf Lower`), typed as the list shows it in the language of the video. `auto` sets a machining value to its calculated one, a list of objects is given by their ids (`property BoundaryShapes 3`). The value can depend on the language: `property Name de: Bohrung \| en: Hole`. Without a value (`property Note`) it only scrolls to the row and points at it, also at a value that is only shown |
| `gcode` | Produces the G-code with the toolbar button (into the recording's folder, without a file dialog) and shows the start of the file. `gcode part` (after `tree` with a part) produces that of this part alone, with its context menu |
| `simresolution Fine` | Sets the resolution of the open simulation window (`Coarse`, `Normal`, `Fine`, `VeryFine`); the simulation starts again |
| `close` | Closes the windows BamCam opened (the simulation) and the G-code shown |
| `highlight tree` | Frames a part of the window and dims the rest: `menu`, `toolbar`, `tree`, `properties`, `drawing`, `messages`, `status`; `none` ends it |
| `wheel x,y 4` | The mouse wheel at a drawing coordinate: steps in (+) or out (−) |
| `rotate -80,-100` | Alt + left drag over these pixels: rotates the view; with the simulation open a plain drag that turns its picture |
| `axis XY` | Clicks the axis indicator: `XY` (Z arrow), `XZ`, `YZ`, `ISO` (its centre) |
| `tree Outline` | Clicks the entry of the drawing tree with this text (the mark of the active layer or part does not count); `tree de: Umrisse \| en: Outlines` for a text that depends on the language; `tree+` adds the entry to what is selected (Ctrl + click) |

Windows BamCam opens (the 3D simulation) are recorded where they are over the main window.

## The voice

The sentences lie ready as sound files in [`speech`](speech), one folder per language (German so far), made once with
[Qwen3-TTS](https://github.com/QwenLM/Qwen3-TTS) (Apache 2.0) and listened to. The voices are made up: no real person was
recorded. Each file is named after the text it speaks, so a changed sentence never keeps its old sound. After changing a
script:

```
python docs/tutorials/speech/speak.py de --check    # what is missing
python docs/tutorials/speech/speak.py de            # speaks it (pip install qwen-tts, ffmpeg; about 4.5 GB on first use)
```

Listen to the new files: such a model sometimes swallows or adds a word; `--again "the sentence"` makes another attempt.
Write whole sentences into the `say` lines, with decimal numbers in words for German (`null Komma drei Millimeter`): the
ready sound files get the text as it is, without the replacements described above. A sentence without a sound file is
spoken by [Piper](https://github.com/rhasspy/piper), as all English ones are.

## Recording one yourself

```
BamCam --demo docs/tutorials/sketch-constraints.demo --demo-lang de [--demo-out <folder>]
```

writes the pictures, `frames.txt`, the captions (`captions.srt`, `captions.vtt`) and `info.json` into the folder
(default: next to the script, `<name>-<lang>`), and `<folder>.mp4` when ffmpeg is installed. Piper is looked for in
`BAMCAM_PIPER`, else in `%LOCALAPPDATA%/BamCamTutorials/piper` (`piper/piper(.exe)` and `voices/*.onnx`); without
it the video has no sound. Use a settings file of its own (`BAMCAM_SETTINGS=...`) so that your own settings stay as
they are. `BAMCAM_IGNORE_CAMBAM=1` and an empty `BAMCAM_SYSTEM` folder record as on a computer without CamBam and without
tool libraries, as the website does (`step-to-part.demo` and `two-sided-part.demo` need that, and the plugins STEP/IGES import and Trochoidal
Milling approved in the settings file).
