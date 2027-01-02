<p align="center"><img src="assets/logo.png" alt="Better Saves logo" width="200"></p>

# Better Saves for Project Zomboid

Automatic save backups and in-game restore for Project Zomboid (Build 42).

<p align="center"><img src="assets/screenshots/go-back.gif" alt="A survivor dies, goes back to a backup and is alive again" width="640"></p>

- **Auto save backups while you play.** One every 60 seconds. The newest 50 are kept, plus one a day for the last
  7 days. You choose how often and how many.
- **Restore from inside the game.** Pick a backup, press one button, and play on.
- **Power cut or corrupted save?** It can leave black holes in your map. Go back to a backup from before it, and your
  base is whole again. If you want your deaths to count, use Better Saves only for this.
- **Bitten?** The last 10 backups from before the bite stay, and after the death the newest of them is already picked.
- **Quick save.** Press **Back up now** whenever you like.
- **Nothing gets lost.** Every backup is checked, and the save you replace is kept as a backup too.

<p align="center"><img src="assets/screenshots/power-cut.gif" alt="After a power cut half of a house is a black hole. A backup from before it is picked, and the house is whole again" width="640"></p>

For singleplayer on Windows. Works with Build 42, tested on 42.23.

## Setup

One time, Windows only:

1. Press **Subscribe** on the **[Steam Workshop page](https://steamcommunity.com/sharedfiles/filedetails/?id=3865082558)**,
   and switch the mod on in the game's **Mods** screen.
2. **[Download the Better Saves helper](https://github.com/nikosdaridis/better-saves-project-zomboid/releases/download/v1.0.5/BetterSavesSetup.msi)**
   and open the file.
3. Play. The Better Saves window says **Active**.

**Windows shows a blue box?** The file is new to Windows. Press **More info**, then **Run anyway**.

**There is no Run anyway?** Then Smart App Control, a part of Windows 11, blocks the file. It lets in only programs that
are signed or widely known.

## In the game

<p align="center"><img src="assets/screenshots/backups.jpg" alt="The Better Saves window with a backup for every minute and a picture of the one that is picked" width="800"></p>

| Where                       | What you find there                                                                          |
| --------------------------- | -------------------------------------------------------------------------------------------- |
| Main menu                   | **Better Saves**: the backups of all your saves                                              |
| Pause menu                  | **Better Saves: backups**: the backups of this save, and **Back up now**                     |
| Load screen                 | **Backups** of the save you picked                                                           |
| After a death               | **Go back to a backup**, with the newest one in which your character is alive already picked |
| Options, Mods, Better Saves | How often to back up, how many backups to keep, and how the helper starts and updates        |

<p align="center"><img src="assets/screenshots/settings.jpg" alt="The settings of Better Saves in the game's options" width="800"></p>

**Game doesn't start?** Open **Better Saves - Go back to a backup** in the Start menu.

## Questions

**Why does it need a helper?** A mod cannot copy files, so a small program does it in the background.

**What does the helper do on my PC?** It watches your saves, makes the backups, and puts one back when you ask. It has
no window and needs no administrator rights.

**Does it start with Windows?** Yes. To start it yourself, switch off **Start the helper with Windows** in the options,
and open **Better Saves - Start** in the Windows Start menu before you play. **Better Saves - Stop** ends it. The game
tells you when Better Saves is off.

**Does it go online?** Only to update itself, from the
[releases](https://github.com/nikosdaridis/better-saves-project-zomboid/releases) of this project. It takes only the
file whose fingerprint (SHA-256) the mod names. To update it yourself, switch off **Update the helper automatically** in
the options, and the game tells you when a new version is available.

**Does it slow the game down?** The game does not stop while you play: the mod saves in small parts, and the helper
copies in the background. The game's own full save, which does stop it for a moment, waits until you sleep or pause. A
new game makes one in its first second, so that its first backup has a picture too.

**Can I use it with a save I already have?** Yes. The Better Saves window tells you when the mod is switched off in some
of your saves, and one button switches it on in all of them.

**How much space do the backups take?** Each takes about a quarter of the save's size. For a save of 200 MB that is
50 MB, or about 2.5 GB for 50 backups.

**What happens to the backups of a game I delete?** They stay for 30 days after you delete it on the Load screen, so
you can still bring it back. The Better Saves window shows the time left, and **Delete now** moves them to the Recycle
Bin. To keep them for good, switch off **Delete backups of deleted games** in the options.

**Where are they?** In `%USERPROFILE%\BetterSaves\backups`. The button **Open folder** shows them. To keep them on
another disk, set `backupRootPath` in `%USERPROFILE%\BetterSaves\config.json`.

**Can I restore one by hand?** Yes, a backup is a plain zip file. Close the game, empty the save's folder in
`%USERPROFILE%\Zomboid\Saves`, and unpack the backup into it.

**Does it work in multiplayer, or on Mac, Linux or Steam Deck?** No. A multiplayer save is on the server, and the helper
is a Windows program.

**How do I remove it?** Unsubscribe from the mod, then uninstall **Better Saves** in Windows' settings, under
**Installed apps**. Your backups stay until you delete the folder `%USERPROFILE%\BetterSaves`.

**Something is wrong?** Press **Report a problem** in the Better Saves window and paste into the thread of that name on
Steam, or [open an issue](https://github.com/nikosdaridis/better-saves-project-zomboid/issues) here.

## Licence

Better Saves is open source under the GNU Affero General Public License, version 3 or any later version: see
[LICENSE](LICENSE) and [NOTICE.md](NOTICE.md). The licence covers the code, not the name Better Saves, its logo or the
pictures of the game.

Better Saves is an unofficial mod. It is not made, endorsed or supported by The Indie Stone.

Thanks to The Indie Stone for creating [Project Zomboid](https://projectzomboid.com/), which made this possible. This is
an unofficial fan production for non-commercial purposes made under the
[Indie Stone Terms](https://projectzomboid.com/blog/support/terms-conditions/).
