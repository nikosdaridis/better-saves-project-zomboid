<p align="center"><img src="assets/logo.png" alt="Better Saves logo" width="200"></p>

# Better Saves for Project Zomboid

Automatic save backups and in-game restore for Project Zomboid (Build 42).

## What it will do

- **Backups while you play.** Your save is backed up every 60 seconds while the game runs. The newest 30 are kept,
  and the newest of each of the last 7 days. You set all three numbers on the game's own options page.
- **Go back from inside the game.** A window in the main menu and the pause menu lists the backups. One button makes
  a backup now, one goes back to a backup: the game leaves the save, the save is replaced and loaded again.
- **Safe while the game runs.** The copy never locks a file of the game and never keeps a half-written one, and the
  game never stops for it.
- **Checked.** Every backup is checked against its own fingerprint before it counts, and again before it is put back.
- **Nothing is lost by going back.** The save you replace is kept as a backup too.
- **Plain zip files.** A backup can be opened and restored by hand.

A mod cannot copy files, so the copying is done by a small helper program for Windows that the mod helps you set up
once. Windows, Build 42, singleplayer saves.

## Licence

Better Saves is free software under the GNU Affero General Public License, version 3 or any later version: see
[LICENSE](LICENSE) and [NOTICE.md](NOTICE.md). The licence covers the code, not the name Better Saves or its logo.

Better Saves is an unofficial mod. It is not made, endorsed or supported by The Indie Stone, the makers of
Project Zomboid.
