Map Importer 0.8.0 (Peripeteia)
===============================

Play your own maps: made in TrenchBroom (.map) or Hammer++ (.vmf), or
modelled as a whole in Blender or the like (.glb, .gltf, .fbx). A
temporary helper until the game's own level importer is out.

This is a test version.

- "Custom maps" in the main menu, under Load Game, lists the maps in
  the folder BepInEx\plugins\MapImporter\Maps. Click one to play it.
- A map can hold walls, a player start, NPCs (all of the game's, with
  patrols), items, lamps, a sun, doors, buttons, ladders, water to swim
  in, triggers, and NPCs to talk to.
- NPCs find their way by themselves: the walkable ground is worked out
  when the map loads.
- You can save in a custom map, see SAVING below. Your saves of the
  game itself are left alone.
- As long as you haven't saved, the quickload key starts the map again
  and reads its file again, so you can save in the editor and try the
  change right away. After a death the reload key does the same.
- The mod comes without maps: make your own, or put maps from others into
  that folder.


SAVING
------
- Save as in the game: with the quicksave key, or in the pause menu.
- The quickload key, and the reload key after a death, bring back the
  save you made or loaded since you started the map.
- In the main menu they are under Load Game, below the game's own saves,
  with the name of the map in front. You can delete them there too.
- Every map has its own saves, in
      BepInEx\plugins\MapImporter\Saves
- In a custom map, Save Game and Load Game in the pause menu list
  everything: the saves of this map, those of other maps with their map
  in front, and those of the story with "Story:" in front. In Save Game
  the others are grey: you can only save over the ones of this map. Story
  saves can only be deleted in the main menu.
- If you change a map, its old saves still work, with the new walls. The
  NPCs and items stay as they were saved, so start the map again to see
  new ones.
- When she comes from another map, the game saves once by itself, under
  the name Autosave (not if autosave is off in the options). Otherwise it
  doesn't save by itself in a custom map.


REQUIREMENTS
------------
- Peripeteia (Steam, PC).
- BepInEx 6 bleeding edge, build 793, Unity IL2CPP x64 (the version the
  mod was tested with). The file is
      BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793+dbc82f0.zip
  from https://builds.bepinex.dev/projects/bepinex_be
  BepInEx 5 and the "Unity.Mono" versions do NOT work: the game is IL2CPP.
- On Linux (Proton), set the launch options in Steam to
      WINEDLLOVERRIDES="winhttp=n,b" %command%


INSTALLATION
------------
1. Open the game folder: in Steam, right-click Peripeteia > Manage >
   Browse local files (the folder with Peripeteia.exe in it).
2. Extract the BepInEx zip into that folder. Next to Peripeteia.exe there
   is now a BepInEx folder, a dotnet folder, winhttp.dll and
   doorstop_config.ini.
3. Start the game once, wait for the main menu, then quit. The first start
   takes a few minutes and needs an internet connection: BepInEx downloads
   Unity's engine libraries once and builds the files mods need from them.
   After that it works offline. A black console window with BepInEx's log
   opens together with the game; that is normal.
4. Extract this mod's zip into the game folder too, so the mod ends up at
       Peripeteia\BepInEx\plugins\MapImporter\MapImporter.dll

Updating from an older version: extract the new zip over the old one, then
copy the TrenchBroom folder again as described below, for the new settings
(in Hammer++ the .fgd is used where it is). All maps are left alone.


SETTING UP TRENCHBROOM
----------------------
TrenchBroom is a free level editor: https://trenchbroom.github.io
The setup is made for version 2026.2.

1. Copy the folder
       BepInEx\plugins\MapImporter\TrenchBroom\Peripeteia
   into
       %APPDATA%\TrenchBroom\games
   (type that into the address bar of the Explorer; make the folder
   "games" if there is none). On Linux it's ~/.TrenchBroom/games
2. Start TrenchBroom, click New map, pick Peripeteia, open the
   preferences there and set the game path to
       BepInEx\plugins\MapImporter\Maps
3. Choose the map format Valve and build. Save the map into that Maps
   folder, under a name of its own.

Pick a texture in the material browser before you draw a block. A block
without one is purple and black in the game.


SETTING UP HAMMER++
-------------------
Hammer++ is a free level editor for Source games:
https://ficool2.github.io/HammerPlusPlus-Website
It only runs with a Source game (Half-Life 2, Team Fortress 2, Garry's
Mod and others). Install it as its own readme says, then follow these
steps. They are new and not tried yet: please say if one doesn't fit.

1. Copy the folder
       BepInEx\plugins\MapImporter\Hammer\materials
   into the folder of that Source game that has gameinfo.txt in it, for
   example Half-Life 2\hl2 or Team Fortress 2\tf
2. Start Hammer++, open Tools > Options > Game Configurations, make a
   copy of the game's configuration there and call it Peripeteia.
3. In the new configuration, remove the game data files (.fgd) and add
       BepInEx\plugins\MapImporter\Hammer\peripeteia.fgd
4. Set the folder for maps (VMF) to
       BepInEx\plugins\MapImporter\Maps
   and start Hammer++ again.
5. Type "peripeteia" into the filter of the texture browser: these are
   the textures the mod has. The Source game's own are purple and black
   in Peripeteia.

Just save the map, it doesn't have to be compiled. Terrain
(displacements) is shown flat for now, and hidden objects are left out.
Hammer's own tool textures work (nodraw, clip, skybox, trigger...), and
so do its lamps and its sun (light, light_spot, light_environment).


BUILDING
--------
- 32 units are one metre. Marie is 64 units high.
- Entities (in TrenchBroom right-click in a 2D view, in Hammer++ take
  the entity tool):
    info_player_start  where she starts
    npc                pick who in the list "name"; "hostile" 0 makes it
                       leave her alone, unless its faction hates her;
                       "talk" makes it talk, see TALKING TO NPCS. NPCs of
                       different factions may fight each other, as in the
                       game: a Basic Rifleman shoots civilians
    patrol             points an NPC walks to: the npc's "target" is the
                       "targetname" of the first point, that point's
                       "target" the name of the next one
    item               pick what in the list "name"
    light              a lamp; "light" is how far it reaches
    light_sun          the sun: brightness, colour, direction, height
  The map itself (worldspawn) has "ambient", light from everywhere, and
  "sky", "sky_turn" and "sky_light": see YOUR OWN SKY.
- Textures: put PNG or JPG files into a folder in Maps\textures. A PNG
  with see-through pixels gets holes there (fences, grates).
  Hammer++ also needs each of them as .vtf and .vmt, in the same size:
  Maps\textures\mine\wall.png goes with materials\mine\wall.vtf
- What a wall is made of decides its bullet holes and how steps sound.
  Put the texture into a folder of that name, for example
  Maps\textures\wood\planks.png, or have the word in its own name, like
  old_wood.png. The game knows
    concrete, metal, wood, carpet, wet, tile, dirt, gravel, grass, glass,
    paper, flesh, sofa
  and everything else counts as concrete. Steps leave marks in dirt, in
  gravel they sound the same without any. In Blender it's the name of the
  material.
- Textures with a special meaning, in "common": clip and sky are solid
  but unseen, nodraw too.


DOORS, LADDERS, WATER, TRIGGERS
-------------------------------
These are made of blocks. Draw the block, click it so that it's selected,
right-click it and choose Create Brush Entity. A door is under Func >
door_rotating there. (In Hammer++: Ctrl+T, then pick the class.) If Func
isn't in that menu, TrenchBroom still has the setup of an older version:
copy the TrenchBroom folder again, see SETTING UP TRENCHBROOM, and start
TrenchBroom anew. These are all of them:

    func_door_rotating  a door that swings open
    func_door           a door that slides to a side, up or down
    func_button         a button for the use key
    func_ladder         a ladder: a flat block against the wall, as high
                        as the edge she shall get to
    func_water          water to swim in
    trigger_once        sets something off when she comes in, once
    trigger_multiple    the same, every time
    trigger_hurt        hurts her while she is in it
    trigger_teleport    takes her to an info_teleport_destination
    trigger_changelevel goes on to another map, she keeps her things

- Doors open with the use key, and NPCs open them too. A locked one only
  opens by a button or trigger.
- Buttons and triggers have a "target": the "targetname" of what they
  set off. Doors of that name open. NPCs and items of that name are not
  there before they are called.
- "message" shows a text on the screen.
- Climb by walking against the ladder, away from it goes down. Jump lets
  go, crouch slides down.
- Swim to where you look. Jump and crouch go up and down.
- Triggers aren't seen in the game, whatever texture they have.
- NPCs neither climb nor swim.
- Maps from Blender can't have these yet.


TALKING TO NPCS
---------------
Everything an NPC says is an entity of its own, called "talk". Place them
anywhere, for example in a row beside the NPC. Each has

    targetname          its name
    text                what the NPC says; \n starts a new line
    answer1 to answer6  what she can answer
    target1 to target6  where that answer leads: the name of the next
                        talk. Empty: the conversation is over
    needs1 to needs6    the name of a talk she must have heard before
                        that answer shows up. Empty: it always does
    target              without answers: the talk that comes next

Then write the name of the first one into "talk" of the npc. "title" is
what it's called while it talks. Such an NPC attacks nobody, whatever
"hostile" says, and other NPCs leave it alone, until she attacks it.

- The use key starts the conversation, in the game's own window.
- An answer can lead back to an earlier talk.
- A talk without answers shows (Continue), or (Leave) if none follows.
- What she has heard is remembered in saves. If none of the answers of a
  talk can be shown yet, she can only (Leave).
- A talk can also set something off, like a trigger: write the name of a
  door, an NPC or an item into "target", and it happens as the NPC says
  it, or into target1 to target6, and it happens with that answer. The
  conversation is over then, unless a talk has that name too.
- In TrenchBroom, arrows show what leads where.
- For now a conversation always begins with the same talk.
- Maps from Blender can't have this yet.


MAPS FROM BLENDER
-----------------
Export the whole map as .glb and put it into the Maps folder. One metre
in Blender is one metre in the game. Meshes become solid walls. Empties
say the rest, by their names:

    player                      where she starts
    npc Basic Rifleman          an NPC that attacks her
    npc friendly Basic Rifleman one that doesn't
    patrol                      hung under an NPC: points it walks to
    item Medkit                 an item
    light 10                    a lamp that reaches 10 metres
    sun                         the sun

The names of NPCs and items are those in the editors' lists (the file
TrenchBroom\Peripeteia\Peripeteia.fgd). An object whose name starts
with NOCOL can be walked through. Glass is shown solid for now.


YOUR OWN SKY
------------
Without one, a map has the red sky of the game's arena. For your own,
put a panorama picture next to the map, as PNG or JPG. That's one
picture of the whole sky all around, twice as wide as high (4096 x 2048
is a good size). Its middle is north, its upper edge straight up.

- Maps from TrenchBroom and Hammer++: write the picture's name into
  "sky" of the map itself (worldspawn). "sky_turn" turns it to the
  right, in degrees; "sky_light" is its brightness in percent.
- Every kind of map, also from Blender: give the picture the name of the
  map and ".sky". "My Room.sky.jpg" goes with "My Room.glb".

The sky doesn't light the map. For the sun, place a light_sun: "angle"
is where it shines to, "height" how high it stands, in degrees. North is
to the right in TrenchBroom's view from above.


IF SOMETHING IS WRONG
---------------------
BepInEx\LogOutput.log says what: textures that weren't found, names that
don't exist, broken brushes and in which line of the file.


UNINSTALL
---------
Delete the folder BepInEx\plugins\MapImporter. Your maps are in it, in
the folder Maps, and your saves in them, in the folder Saves: keep a
copy. The saves of the game itself aren't touched by the mod.


THANKS
------
The readers for .glb, .gltf and .fbx come from Shibsol's PeriImporter
(https://github.com/Shibsol/PeriImporter), used with their permission.


CHANGELOG
---------
0.1.0 - first test version
0.1.1 - the picture was black
0.1.2 - walls glowed so much that their textures hardly showed
0.1.3 - NPCs and items placed without picking a name were left out
0.1.4 - the quickload key did not start the map again
0.1.5 - rain splashed inside closed rooms
0.1.6 - the smallest drops still splashed inside
0.2.0 - plays maps made in Hammer and Hammer++ (.vmf), with a setup for it
0.4.0 - maps can have their own sky (a panorama picture)
0.4.1 - the own sky was too pale
0.4.2 - the ground turned pale toward the sun
0.4.3 - the test maps are no longer part of it
0.5.0 - doors, buttons, ladders, water and triggers
0.6.0 - saving in custom maps
0.6.1 - these saves are under Load Game in the main menu too
0.6.2 - she lost her things on the way to another map
0.6.3 - in a custom map Load Game lists all saves, not only its own
0.6.4 - Save Game does too, the others in grey
0.6.5 - bullet holes and steps fit the texture, no longer all concrete
0.7.0 - NPCs to talk to, with answers to pick
0.7.1 - NPCs that talk stay out of fights: a guard shot a civilian
0.7.2 - marks of bullets and steps in dirt have its colour, not orange
0.7.3 - they were greyish
0.8.0 - answers that only show up once she has heard a certain talk
