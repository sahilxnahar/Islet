# Islet in other languages

English is written in the code, as it always was. Each other language is a folder here
with one text file per project, in the format translation programs already open.

## Writing text

Projects whose text has been converted have these in scope everywhere:

```csharp
title.Text = Tr("Break over");                                   // a sentence
title.Text = Tr($"A {minutes}-minute break has started.");       // with values, in any order
title.Text = Plural(n, $"{n} file", $"{n} files");               // that depends on a count
button.Content = Tr("Open", "button");                           // a word with two meanings
Keywords = TrKeywords("timer countdown");                        // searched by, never shown
```

A page in XAML stays in English and gets one line after `InitializeComponent()`:
`PageText.Translate(this);`. That covers what is read aloud as well as what is seen.
Inside a template or a style it cannot reach, so write `Text="{l:Tr 'Copied'}"` there,
with `xmlns:l="clr-namespace:Islet.Core.Languages"`.

- **Whole sentences.** Not `"Turn " + (on ? "off" : "on")`, but one `Tr` for each. The
  words around a changed word change too, in most languages.
- **Write the sentence inside `Tr(…)`**, not in a variable; the tool has to find it.
- **Never compare, save or look something up by shown text.** Give it an id.
- **Leave in English:** log lines, exceptions, the problem report, file formats, settings
  and command ids. The tool knows most of them. For the rest, write a comment on or
  above the line with `Not translated` in it, and why.
- **Room to grow.** `MinWidth` and `Auto`, not `Width`; wrap; no fixed heights.
- **Numbers and dates are not part of this.** They follow the Windows region, and files are
  read and written as before. For the name of a day inside a sentence there is
  `LanguageChoice.Culture`.

After changing any text, run `src\Islet.Languages\update.ps1`. It adds new sentences to
every language, and sets aside the translation of one you reworded, showing English until
somebody has looked at it. `run-checks.ps1` beside it fails if you forgot.

To see what you missed, put `{ "Language": "qps-ploc" }` in `%APPDATA%\Islet\language.json`
and start Islet. Translated text comes out `[Ļîķé ţĥîš ~~~~]`, a third longer. Anything
still in plain English is not wrapped, and anything cut off needs more room.

## Converting a project

1. Put this last in its project file: `<Import Project="..\Islet.Core\Languages\Languages.targets" />`
2. `update.ps1 report Islet.Modules.Snap --list` says what there is to wrap.
3. Wrap it, run `update.ps1`, translate, run the checks.

## Adding a language

You do not need to be a programmer, or to build Islet.

1. Make the files: `update.ps1 new ta`, or ask for them in an issue. `ta` is the
   language's code.
2. Open them in [Poedit](https://poedit.net), or any text editor. Translate `msgstr`, and
   leave names in braces, like `{minutes}`, as they are; you may move them.
3. To see it, copy the folder into `languages` beside `Islet.exe`, choose the language in
   Islet's settings, and restart Islet.
4. Anything you leave empty is shown in English. Send what you have.

The file `Islet.Languages.po` speaks for the whole language. `X-Islet-Name` is what the
list calls it. While `X-Islet-Status` is `draft` it is marked as not finished, and Islet
does not switch to it by itself. A native speaker who has read all of it changes that to
`ready`. How the language counts is the `Plural-Forms` line; `new` fills it in for common
languages, and [gettext's list](https://www.gnu.org/software/gettext/manual/html_node/Plural-forms.html) has others.

## Why it works like this

| | `.resx`, .NET's own | This |
|---|---|---|
| A place that shows text | a made-up name, and the English in a second file | `Tr(…)` round the English |
| A missing translation | English, or the name if that is wrong | always English |
| Plurals, two meanings | by hand | in the format |
| Rewording the English | nobody is told | the old translation is set aside |
| Adding a language | Visual Studio or a tool for it, and a build | a text editor and a restart |
| While Islet runs | another dll per project and language | one text file each, read once |

Fixing a typo in the English does set its translations aside, which is the price of having
no names. `update.ps1` keeps the old translation beside the new English, so it is a matter
of agreeing to it.

The language is settled the first time any text is wanted and changes only when Islet
starts. Text is built in a great many places, some of them once and for good, and a page
half in each language is worse than a restart. Nothing may call `Tr` before
`SettingsBackup.ApplyPending()`, because a restore can bring the setting with it.

Not covered: languages written from right to left, and counts that are not whole numbers.
