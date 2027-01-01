BLUE PRINCE MULTIPLAYER - BETA 0.1b
by Ipnats. Unofficial two-player co-op mod. Not affiliated with Dogubomb or the publisher.

BACK UP YOUR SAVES FIRST. With the game closed, copy this folder:
%USERPROFILE%\AppData\LocalLow\Dogubomb\BLUE PRINCE\storage

REQUIREMENTS (both players)
- Blue Prince on Steam (developed on game version 1.1.10.29)
- MelonLoader 0.7.3, x64: https://github.com/LavaGang/MelonLoader/releases
- The same version of this mod

INSTALL
1. Install MelonLoader into the Blue Prince folder.
2. Copy the folders "Mods" and "UserLibs" from this archive into the
   game folder. "UserLibs\webrtc-apm.dll" removes echo and noise in the
   voice chat. Without it the voice chat still works, just unfiltered.
3. Start the game. The first start with MelonLoader takes a few minutes.

PLAY
1. Both players start the game and choose MULTIPLAYER in the main menu.
2. One player chooses HOST and invites the other through Steam.
   The other chooses JOIN, then INVITES, and clicks the host's name.
3. The guest stays in the menu. When the host loads a profile, the
   guest's game starts by itself, in a copy of the host's profile.
4. The day ends once both players are done.
T opens the chat (the key can be changed in MULTIPLAYER, SETTINGS).
Gestures: 6 waves, 7 points at what you look at, 8 thumbs up, 9 "come here".
With headphones you can hear where the other player is: through open doors
or muffled behind walls. MULTIPLAYER, SETTINGS, ROOM ACOUSTICS turns it off.
/help in the chat lists the test commands.

VOICE CHAT (off until you turn it on)
Both players choose MULTIPLAYER, SETTINGS, VOICE CHAT, PUSH TO TALK, then
hold V to talk. OPEN MIC and ONLY LISTEN are available too. You hear the
other player from where they stand, through doors and walls. The host can
change that in LOBBY SETTINGS.
- The microphone stays closed until you turn voice chat on, and an icon
  shows whenever it is open. Your voice goes to the other player through
  Steam. Nothing is recorded.
- Use headphones, and leave the Discord call, or you hear each other twice.
- Bluetooth headsets often switch the whole game to phone quality while the
  microphone is open. Choose another microphone under MICROPHONE.
- An open microphone can cost some frames per second on laptops.

PROBLEMS
Please send "UserData\BluePrinceMultiplayer.log" from the game folder of
both players. Save it before you restart the game, and check it for names
you do not want to share.

UNINSTALL
Delete "Mods\BluePrinceMultiplayer.dll" and "UserLibs\webrtc-apm.dll".

Libraries used: Concentus (Opus) and WebRTC audio processing from SoundFlow,
see THIRD-PARTY-LICENSES.txt.
