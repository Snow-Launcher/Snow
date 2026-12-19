# A game's language is written into the game itself when picked; missing ones download first

Status: Accepted

## Context
Games read their language from their own registry settings. Writing them may need admin rights on Windows. A
language whose files are not on disk has to be downloaded before it can be used.

## Decision
A language picked on the game page whose files are on disk is set in the game itself at once (its registry; Windows
may ask for admin rights once); launches only read it. A language not on disk is downloaded through the Downloads
queue (asked first); the list shows the current language until the files are there, and when the language job ends
the picked language becomes the game's if its files are now on disk.

## Consequences
- Launches stay free of elevation prompts.

## Where
- `src/Snow.Gui/ViewModels/GameViewModel.Languages.cs` (language selection and language job handling)
