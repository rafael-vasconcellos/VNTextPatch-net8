# About

A tool for extracting original text from, and patching translated text into, a variety of visual novel formats. Upgraded to .NET 8, now it can be compiled for linux, webassembly, etc.  

Original repo: [arcusmaximus/VNTranslationTools](https://github.com/arcusmaximus/VNTranslationTools)  
Base fork: [hentaitaku/VNTranslationTools](https://github.com/hentaitaku/VNTranslationTools)  

## Table of Contents

- [Changelog](#changelog)
- [About VNTextPatch](#about-vntextpatch)
  - [Installing a published release](#installing-a-published-release)
    - [Windows PowerShell](#windows-powershell)
    - [Via Python](#via-python)
  - [Usage](#usage)
  - [Engines](#engines)
  - [Character name translation](#character-name-translation)
  - [Word wrapping](#word-wrapping)
  - [Shift JIS extension](#shift-jis-extension)

## Changelog

+ upgraded project to latest LTS .NET version
+ **Removed** suport for KiriKiri SCN Scripts because **FreeMote** uses net4.8
+ implemented multiplatform `ProportionalWordWrapper` using SkiaSharp
+ added useful scripts in `scripts`
  + linux and WASM releases alonside windows
  + simplified multiplatform installation
+ enhance extraction statistics logs
+ enhanced logging with `Microsoft.Extensions.Logging`
+ removed the dependency on `names.xml` and `template.xlsx`
+ flexibilize the usage of `settings.xml`
+ auto generate `settings.xml` after `extractlocal`
+ creates the output folder if it doesn't currently exists
+ add `-h` and `--help` options
+ add `JsonlScript` for handling JSON Lines format
+ add output format option and improve usage instructions
+ add `YamlScript` for handling YAML format. you can generate a single YAML file containing all of the game dialogue, so you can throw it in the AI chatbot of your preference.
+ enhance insertion statistics logs for all scripts
+ add `MarkdownScriptCollection` for handling the YAML/YML wrapped in markdown with VNDB data
+ add YU-RIS V2 and V5 configuration (yscfg)
+ enhance YU-RIS files parsing
+ Implement spacing-based padding for word wrapping
+ Flexibilize `FolderScriptCollection` to contain different kind of files and exportations

**Replaced libs:**  
+ System.Configuration -> Microsoft.Extensions.Configuration  
+ Newtonsoft.json -> System.Text.Json
+ NPOI -> ClosedXML

## To do

pack/unpack of some popular engines

- Kirikiri (xp3)
- YU-RIS (ypf)
- Godot
- Wolf
- Unity
- Ren'py (rpa)
- Tyrano


## About VNTextPatch

### Installing a published release

The installation scripts download the platform-specific archive from the latest stable GitHub release (pre-releases are skipped unless you opt in with `-Prerelease` / `--prerelease`). Installations are placed in a versioned subdirectory; existing versions are not overwritten.

#### Windows PowerShell
Run it directly from the repository without cloning it:

```powershell
irm https://raw.githubusercontent.com/rafael-vasconcellos/VNTextPatch-net8/master/scripts/install.ps1 | iex
```

Installing the **latest pre-release** (cannot be combined with `-Version`):

```powershell
irm https://raw.githubusercontent.com/rafael-vasconcellos/VNTextPatch-net8/master/scripts/install.ps1 | pwsh -NoProfile -File - -Prerelease
```

Installing specific version:
```powershell
irm https://raw.githubusercontent.com/rafael-vasconcellos/VNTextPatch-net8/master/scripts/install.ps1 | pwsh -NoProfile -File - -Version v1.0.100
```

The Windows build is installed under `%LOCALAPPDATA%\Programs\VNTextPatch`. To choose another installation root, use `-InstallRoot` and `-BinDir`:

```powershell
irm https://raw.githubusercontent.com/rafael-vasconcellos/VNTextPatch-net8/master/scripts/install.ps1 | pwsh -NoProfile -File - -InstallRoot 'C:\Tools\VNTextPatch' -BinDir '%appdata%\.local\bin'
```

you can set environment variables before downloading and running the script:

```powershell
$env:VNTP_INSTALL_ROOT = 'C:\Tools\VNTextPatch'
$env:VNTP_BIN_DIR = '%appdata%\.local\bin'
irm https://raw.githubusercontent.com/rafael-vasconcellos/VNTextPatch-net8/master/scripts/install.ps1 | iex
```

#### Via Python

Run it directly from the repository without cloning it (should work on all platforms):

```bash
curl -fsSL https://raw.githubusercontent.com/rafael-vasconcellos/VNTextPatch-net8/master/scripts/install.py | python -
```

Or (powershell only)

```powershell
irm https://raw.githubusercontent.com/rafael-vasconcellos/VNTextPatch-net8/master/scripts/install.py | py -
```

Installing the **latest pre-release** (cannot be combined with `--version`):
```bash
curl -fsSL https://raw.githubusercontent.com/rafael-vasconcellos/VNTextPatch-net8/master/scripts/install.py | python - --prerelease
```

Or (powershell only)

```powershell
irm https://raw.githubusercontent.com/rafael-vasconcellos/VNTextPatch-net8/master/scripts/install.py | py - --prerelease
```

Installing specific version:
```bash
# should work on all platforms
curl -fsSL https://raw.githubusercontent.com/rafael-vasconcellos/VNTextPatch-net8/master/scripts/install.py | python - --version v1.0.100

# windows powershell
irm https://raw.githubusercontent.com/rafael-vasconcellos/VNTextPatch-net8/master/scripts/install.py | py - --version v1.0.100
```

By default, the Linux build is installed under `~/.local/opt/VNTextPatch`. To choose another installation root, pass it as argument:

```bash
# should work on all platforms
curl -fsSL https://raw.githubusercontent.com/rafael-vasconcellos/VNTextPatch-net8/master/scripts/install.py | python - --install-root ~/apps/VNTextPatch --bin-dir ~/.local/bin

# windows powershell
irm https://raw.githubusercontent.com/rafael-vasconcellos/VNTextPatch-net8/master/scripts/install.py | py - --install-root ~/apps/VNTextPatch --bin-dir ~/.local/bin
```

### Usage

The command line syntax is as follows:

```
Usage:

VNTextPatch extractlocal <source> <scripts>
VNTextPatch insertlocal <source> <scripts> <patched>
VNTextPatch insertgdocs <source> <spreadsheetId> <patched>

    <source>     folder containing original game files
    <scripts>    folder to receive text files
    <patched>    folder to receive patched game files
    <spreadsheetId>    ID of a Google Docs spreadsheet

Excel:

VNTextPatch extractlocal <source> <script.xlsx>
VNTextPatch insertlocal <source> <script.xlsx> <patched>

YAML/YML:

VNTextPatch extractlocal <source> <script.yaml>
VNTextPatch insertlocal <source> <script.yaml> <patched>

YAML/YML wrapped in markdown with VNDB data:

VNTextPatch extractlocal <source> <v2002.md>
VNTextPatch insertlocal <source> <v2002.md> <patched>

Options:
    -h, --help    Displays this screen
    --output=<value>    Output format of the script text files. JSON or JSONL. Default is JSONL
```

The input folder should only contain the original scenario files. If it contains files of another format, VNTextPatch may not be able to determine the input format to use.

Depending on the game, some customization in the tool's source code may be needed. For example, Kirikiri .ks files have no uniform way of indicating character names in dialogue lines, so you may need to extend KirikiriScript.cs to make the tool aware of the method your specific game uses.

### Engines

Currently the following engines are supported:

| Engine                               | Extension(s)   | Remarks                                                                        |
| ------------------------------------ | -------------- | ------------------------------------------------------------------------------ |
| AdvHD                                | .ws2           |                                                                                |
| ArcGameEngine                        | .bin           |                                                                                |
| Artemis                              | .asb/.ast/.txt | Append `--format=artemistxt` to command line for .txt                          |
| Buriko General Interpreter/Ethornell | (none)         | Append `--format=ethornell` to command line                                    |
| CatSystem2                           | .cst           |                                                                                |
| Cyberworks C,system                  | .a0            |                                                                                |
| KaGuYa                               |  message.dat   |                                                                                |
| Kirikiri                             |  .ks/.scn/.txt | Append `--format=kirikiriks` to command line for .txt                          |
| Majiro                               | .mjo           |                                                                                |
| Musica                               | .sc            |                                                                                |
| Mware                                | .nut           |                                                                                |
| Propeller/Stuff Script Engine        | .msc           |                                                                                |
| RealLive                             | .txt           | Append `--format=reallive` to command line                                     |
| Ren'Py                               | .rpy           |                                                                                |
| ShSystem                             | .hst           |                                                                                |
| Silky's/AI6WIN                       | .mes/.map      |                                                                                |
| Qlie                                 | .s             |                                                                                |
| Softpal                              | script.src     | Make sure text.dat and point.dat are available in the same folder              |
| SystemNNN                            | .nnn/.spt      |                                                                                |
| TmrHiroAdvSystem                     | .srp/(none)    | Append `--format=tmrhiroadvsystemtext` to command line in case of no extension |
| Whale                                | .txt           | Append `--format=whale` to command line                                        |
| YU-RIS                               | .ybn           |                                                                                |

The tool can extract text into Excel workbooks (.xlsx) or JSON files (.json), and reinsert text from Excel, JSON, or Google Docs Spreadsheets. Working with .xlsx files does not require Microsoft Excel to be installed.

To use `insertgdocs`, you need either a Google API key or a Google service account. Both can be created and managed on the [Google Cloud Dashboard](https://console.cloud.google.com/apis/credentials).
* If you want to use an API key, open VNTextPatch.exe.config and paste the key in the entry called "GoogleApiKey".
* If you want to use a service account, place the account's private key in a file called "google-service-account.json" next to VNTextPatch.exe.

The Google Spreadsheet API needs to be enabled for the API key/service account.

### Character name translation
After running `extractlocal`, VNTextPatch will populate a file called names.xml with all the character names it encountered. If you add translations for these names inside this file and run `extractlocal` again, the newly extracted spreadsheet will have the translated names prefilled as a convenience.

### Word wrapping
Most visual novel engines do not support automatic word wrapping. While it's sometimes possible to change their code to add this support, it's generally easier to "precalculate" the word wrapping by adding explicit line breaks in the patched game files. VNTextPatch can add these line breaks automatically for both monospace fonts (MonospaceWordWrapper.cs) and proportional fonts (ProportionalWordWrapper.cs). Both classes can be configured in VNTextPatch.exe.config. You may need to adapt the tool's source code to make it use the wrapper you want.

### Shift JIS extension
Many visual novel engines use Shift JIS (more specifically Microsoft code page 932) to encode text, meaning they can't display characters not supported by this code page. Even in English, though, there are words such as "café" that contain such unsupported characters.

VNTextPatch offers a facility called "SJIS tunneling" for solving this problem. When patching a translation into a game file, it'll detect unsupported characters, replace them by unused SJIS code points (so they'll be accepted by the game), and store the mapping from the unused code point to the original character inside a separate file called "sjis_ext.bin". The proxy DLL (described in the section below) will then read this file, and whenever the game renders text on screen, replace any unused code points by their corresponding original character.

This approach makes it possible to have a large number of otherwise unsupported characters - enough to, say, translate a SJIS game to simplified Chinese. There's no need for the classic approach of shipping a modified font with the glyphs of certain Japanese characters replaced by those of another language.

By default, sjis_ext.bin is created inside the output folder, next to the patched game files. You can pass a fourth argument to `insertlocal` and `insertgdocs` to specify an alternative path (which should include the file name). The proxy DLL expects the file to be in the same folder as the game .exe.