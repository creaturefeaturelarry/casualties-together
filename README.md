

<div align="center">
<a href="https://www.nexusmods.com/scavprototype/mods/67">
<img alt="Casualties: Together" src="https://github.com/creaturefeaturelarry/casualties-together/raw/refs/heads/main/.github/ct-banner-snow.gif">
</a>
</div>

<div align="center">
   
[![Stars](https://img.shields.io/github/stars/creaturefeaturelarry/casualties-together?style=flat-square&label=Stars&color=orange&logo=github)](https://github.com/creaturefeaturelarry/casualties-together/releases)
[![Latest Release](https://img.shields.io/github/v/release/creaturefeaturelarry/casualties-together?style=flat-square&include_prereleases&logo=github&label=Version)](https://github.com/creaturefeaturelarry/casualties-together/releases/latest)
[![Github Downloads](https://img.shields.io/github/downloads/creaturefeaturelarry/casualties-together/total?style=flat-square&color=blue&logo=github&label=Downloads)](https://github.com/creaturefeaturelarry/casualties-together/releases)
[![NexusMods](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2Fjimmyking9999999%2FMetadata-generator%2Fmain%2Fbadges%2Fcasualties-together.json&style=flat-square&label=NexusMods)](https://www.nexusmods.com/scavprototype/mods/67?tab=files)
[![Thunderstore](https://img.shields.io/thunderstore/dt/CasualtiesTogether/CasualtiesTogether?style=flat-square&logo=thunderstore&logoColor=white&label=Thunderstore&color=0066cc)](https://thunderstore.io/c/casualties-unknown/p/CasualtiesTogether/CasualtiesTogether)
[![Game Version](https://img.shields.io/badge/Game_Version-v1.1.0-darkgreen?style=flat-square&logo=steam)](https://store.steampowered.com/app/4576490)<br>
[![Website](https://img.shields.io/badge/Website-a?style=flat-square&color=gray)](https://casutogether.com)
[![Buy Me A Coffee](https://img.shields.io/badge/Buy%20Me%20a%20Coffee-ffdd00?&logo=buy-me-a-coffee&style=flat-square&logoColor=black)](https://casutogether.com)
[![Casualties: Together](https://img.shields.io/badge/Casualties%3A%20Together%20Discord-%235865F2.svg?logo=discord&style=flat-square&logoColor=white)](https://discord.gg/SA6H7mA6De)
[![Target Planet](https://img.shields.io/badge/Casualties%3A%20Unknown%20Discord-%235865F2.svg?logo=discord&style=flat-square&logoColor=white)](https://discord.com/channels/955738554129063947/1470206122844618802)
</div>

### Online Multiplayer Co-op mod for game ["Casualties: Unknown"](https://store.steampowered.com/app/4576490)<br/>

## Support developer:

<a href="https://www.buymeacoffee.com/casualtiestogether"><img alt="Buy Me A Coffee" src="https://img.buymeacoffee.com/button-api?font_family=Lato&slug=casualtiestogether&button_colour=ffdd02"/></a>

Or offer gifts <a href="https://www.buymeacoffee.com/casualtiestogether"><img src="https://github.com/creaturefeaturelarry/casualties-together/raw/refs/heads/main/ScavPrototypeMP/assets/textures/dune_stare.png" width="20" alt="icon"></a>

# Install Guide:

### Requirements:
Download Game: https://store.steampowered.com/app/4576490<br/>
Download BepInEx: https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.5/BepInEx_win_x64_5.4.23.5.zip<br/>
Download Co-op Mod: [https://www.nexusmods.com/scavprototype/mods/67](https://www.nexusmods.com/scavprototype/mods/67?tab=files)<br/>

<details><summary>

### Click to show full install guide.
</summary>

1. Download all the prerequisistes ^^^^^^ 

2. Go to the game root directory.
    - In Steam, Right click on the game.
    - Click `Manage > Browse local files`


3. Unzip `BepInEx*.zip` into the game root directory.

4. Unzip `MPMod*.zip`, open `mod` folder and move the contents into the game root directory.

5. Now it should look like this 
   
![alt text](https://github.com/creaturefeaturelarry/casualties-together/raw/refs/heads/main/.github/tut_1.png)

7. Go back to steam and click **Play**.

8. In main menu, multiplayer related buttons should appear.
    - (To go back to singleplayer you need to press the `Deactivate MP Mod` button in `Settings > General`!)

9. (optional) Upvote/Share/Support the mod.

## Linux / Steam Deck

The game runs through **Proton**. The mod works the same way, with one extra step: Proton has to be told to load BepInEx's `winhttp.dll`.

### Option A: Install script (recommended)

Open a terminal (on Steam Deck: switch to Desktop Mode and open **Konsole**). Close the game, then run:

```bash
curl -fsSL https://raw.githubusercontent.com/creaturefeaturelarry/casualties-together/main/scripts/install_linux.sh | bash
```

The script:
- finds the game in any of your Steam libraries (native Steam, Flatpak and Snap are all supported),
- downloads and installs BepInEx 5.4.23.5,
- downloads and installs the latest Casualties: Together release,
- tells you the launch option to set (see step 2 below).

Options (add after `bash -s --` when piping, e.g. `... | bash -s -- --uninstall`):

| Option | What it does |
| --- | --- |
| `--game-dir PATH` | Use this game folder instead of auto-detecting it |
| `--mod-zip FILE.zip` | Install from a mod zip you already downloaded (for example from Nexus) |
| `--uninstall` | Remove the mod and the BepInEx loader (keeps your BepInEx configs and logs) |

### Option B: Manual install

1. Follow steps 1–4 of the Windows guide above. Use the **same Windows BepInEx zip** (`BepInEx_win_x64`), not the Linux one, because the game runs under Proton.
   - To find the game folder: Steam > right-click the game > `Manage > Browse local files`.
   - Usually `~/.local/share/Steam/steamapps/common/CasualtiesUnknown`, or `~/.var/app/com.valvesoftware.Steam/.local/share/Steam/steamapps/common/CasualtiesUnknown` for Flatpak Steam.
2. **Set the launch option** (required with either option): Steam > right-click the game > `Properties > General > Launch Options`, and paste:
   ```
   WINEDLLOVERRIDES="winhttp=n,b" %command%
   ```
   This tells Proton to load BepInEx's `winhttp.dll` instead of its own.
3. Launch the game through Steam.

### Linux troubleshooting

- **No multiplayer buttons and no `BepInEx/LogOutput.log` file:** BepInEx isn't loading. Check the launch option for typos. The quotes must be plain `"` characters, not the curly quotes some chat apps insert.
- **`LogOutput.log` exists but there's no MP mod:** open the log and look for errors, then make sure `BepInEx/plugins/Together/CasualtiesMP.dll` exists.
- **Game won't start at all:** in `Properties > Compatibility`, force a recent Proton version (Proton Experimental or the latest stable).
- **To play vanilla temporarily:** clear the launch option. BepInEx stays installed but won't load.

</details>
</details>
<br>



    
# Warning:
If installation doesn't work, Try again.
 - Or cry at people in "Casualties: Together" discord server: [https://discord.gg/FrBX3srzzG](https://discord.gg/FrBX3srzzG)

Make sure to launch the game through Steam Library if Steam Lobbies don't work.

It's recommended to have good internet connection for optimal experience.


!!!<br>
IF YOU ENCOUNTER ANY GLITCHES, CRASHES, OTHER ISSUES - BLAME THE MOD, NOT THE ORIGINAL DEVELOPER OF THE GAME<br>
!!!

To go back to singleplayer you need to press the `Deactivate MP Mod` button in `Settings > General`!


# Features:
Steam Lobbies<br>
Steam replay timeline marks<br>
Real voice chat with in-game effects.<br/>
Middle Mouse Button to point at a location.<br>
Right click to interact and heal other players.<br> 
Huddle with others to share body temperature.<br>
Spectator mode when dead.<br>
Hunger and thirst is slowed down.<br>
Carry and help your incapacitated friends.<br>
Most of these features can be tweaked in the in-game console.<br>
Also this mod can run as a dedicated server.<br>




# Full feaure list:

Disabled sleeping. (tied to the rule "EnableSleep" )<br>
Disabled time scale buttons. (don't try re-enable this actually)<br>
Player friendly fire can be enabled with the "PVP" rule.<br>
Middle mouse click to highlight a location at your cursor, for the other players to see.<br>
Stand close to other players to share body temperature.<br>

Text chat and Voice chat are dependent on your characters ability to speak, same distortions apply to your messages.<br>
MP3 Player now is a boombox instead of replacing background music.<br>

Right click on a player to open a player interaction context menu.
 - Inspect health panel and perform any actions.
 - Inspect their inventory and take their items. 
 - Use any usable item on them (Feeding).

When a player dies, they are put into spectator mode.
 - All dead players respawn after living players reach the next level.
 - (if rule "Permadeath" is true, respawns are disabled)
 - Player can be revived from traders.
   
To continue to the next layer, half of all players must reach the end. 
 - Straggles will get killed if they take too long.
 - Only the Host gets prompted to continue the run.
 - DrillPod works the same, all players must be in the pod to continue.
 - (tweaked by the rule "LayerFinishConditionPlayerPercent")

Player health regen and decay is tweaked.
 - Death is much faster if there are no comrades nearby. ( tweaked by the "AdditionalHealthDecay" rule )
 - Health regeneration is boosted. ( tweaked by the "AdditionalHealthRegen" rule)

All these rules can be changed only by the Host by running the command "rule [rule name] [new value]"<br>

You can eat your friends after they died. 
 - The rule "CanAmputateHealthyPlayers" allows you to steal limbs of living players.

Traders first impression reputation is calculated from the prettiest of the bunch.<br>



# How to enable all console commands:

The Host must enter this console command:<br>
```rule sv_cheats 1```<br>
**To let Client into server console mode they need "admin" privilege.**<br>
&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;**(Given by "adminpriv [player]" or "adminpriv-password")**



# Building:

Run script `scripts/prepare_workspace.py`

It copies the game and installs bepinex.

**Visual Studio 2022** is recommended.

Open the project and compile it.

Hit F5

You have to launch multiple instances of the game manually or using scripts.

Uuhh <img src="https://media1.tenor.com/m/qPyvaruhJsYAAAAd/drooling-cat-lord-im-one.gif" width="20">   


# Credits:

Credits are listed in "About" menu inside the mod.<br>
[Krokosha666](https://github.com/Krokosha666) Original developer. (Retired)

### Contributors:
[Creature](https://github.com/creaturefeaturelarry) Current owner. Lead developer.<br>

[Dune](https://github.com/Jyan-sei) - Sync, Optimizations, Optimization/Inventory/Skin mod (msr) merges, Memory leak fixes, Bug fixes, Netcode, Full release update, Skin editor site  <br>

[VtLoader](https://github.com/vtloader) - Bug fixes, Locale  <br>

[Sharkmare](https://github.com/Sharkmare) - Skin (msr) bug fixes + improvements, UI fixes, Netcode fixes, Bug fixes  <br>
  
[Dogederp](https://github.com/dogederp) - Multiplayer Sprite Replacer (msr) + maintenance of it<br>

[Gary the Cat](https://github.com/Garythecat89), [Dannad](https://github.com/danxnader), [Meow](https://github.com/SprightlyHawk8), [Jimmyking](https://github.com/jimmyking9999999), [Kidihh](https://github.com/Kidihh), [Dawn](https://github.com/hehdawn), [mayzmae](https://github.com/mayzmae), ItsVoidSK<br>

...And a bunch of playtesters and supporters

