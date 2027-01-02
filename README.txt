Map Importer 0.25.0 (Peripeteia)
================================

Play your own maps: made in TrenchBroom (.map) or Hammer++ (.vmf), or
modelled as a whole in Blender or the like (.glb, .gltf, .fbx). A
temporary helper until the game's own level importer is out.

This is a test version.

- "Custom maps" in the main menu, under Load Game, lists the maps in
  the folder BepInEx\plugins\MapImporter\Maps. Click one to play it.
- A map can hold walls, a player start, NPCs (all of the game's, with
  patrols), items, furniture, models of your own, lamps, a sun, doors,
  buttons, lifts, ladders, water to swim in, triggers, NPCs to talk to,
  things to search, shops, windows that break, music, sounds, notes to
  read and entries for her journal.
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
                       game: a Basic Rifleman shoots civilians.
                       "weapon" gives it another gun, pick one in the
                       list. Blades and the RPG-7 don't work.
                       "squad" makes them stick together, see SQUADS
    patrol             points an NPC walks to: the npc's "target" is the
                       "targetname" of the first point, that point's
                       "target" the name of the next one. Stairs and ways
                       for NPCs should be 1.5 metres (48 units) wide
    item               pick what in the list "name"
    journal,           see HER JOURNAL
    ending
    note               see NOTES TO READ
    model, furniture   see MODELS AND FURNITURE
    light              a lamp; "light" is how far it reaches. It can be
                       switched, see KEYS, LIFTS, LAMPS
    light_sun          the sun: brightness, colour, direction, height
  The map itself (worldspawn) has "ambient", light from everywhere,
  "rain" (0: it doesn't rain in this map), and "sky", "sky_turn" and
  "sky_light": see YOUR OWN SKY.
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
    func_lift           a lift, see KEYS, LIFTS, LAMPS
    func_ladder         a ladder: a flat block against the wall, as high
                        as the edge she shall get to
    func_water          water to swim in
    func_glass          a window, see GLASS
    trigger_once        sets something off when she comes in, once
    trigger_multiple    the same, every time
    trigger_hurt        hurts her while she is in it
    trigger_music       an area with its own music, see below
    trigger_teleport    takes her to an info_teleport_destination
    trigger_changelevel a way out: to another map, she keeps her things,
                        or to the main menu if its "map" is empty

- Doors open with the use key, and NPCs open them too. A locked one only
  opens by its key, a button or a trigger.
- A door creaks when it opens and shuts. For another sound, put a file
  into Maps\sounds (OGG, MP3 or WAV, up to 20 seconds) and write its name
  into the door's "sound". It plays to its end, even if the door is faster.
  With "sound_stop" 1 it ends as soon as the door stops moving.
- Buttons and triggers have a "target": the "targetname" of what they
  set off. Doors of that name open. NPCs, items, notes and furniture of
  that name are not there before they are called. Music and sounds of that
  name play. Actions happen, see ACTIONS.
- "message" shows a text on the screen.
- Climb by walking against the ladder, away from it goes down. Jump lets
  go, crouch slides down.
- Swim to where you look. Jump and crouch go up and down.
- Triggers aren't seen in the game, whatever texture they have.
- NPCs neither climb nor swim, and they don't take lifts.
- Maps from Blender can't have these yet.


SQUADS
------
Soldiers who leave her alone ("hostile" 0) don't care when she hurts one
of the others. Give all who belong together the same "squad", any number
or name, and they do: hurt one of them, and the whole squad attacks her,
wherever they stand. They also tell each other where she is.

- "hostile" 0 isn't enough for factions that hate her anyway, like the
  Bandits: they attack her at first sight. Give them a talk, then they
  are peaceful until somebody of their squad is hurt.
- NPCs that talk can be in a squad, too. Their talks end then.
- If one of a squad has "hostile" 1, all of them attack her from the start.
- One who dies at once can't call the others. They only find out when
  they see the body, as in the game.


KEYS, LIFTS, LAMPS
------------------
- A door with a "key" is locked until she has that item on her. Pick one
  of the game's keys from the list, or type the name of any other item.
  Then place that item somewhere for her to find. The key isn't used up.
  Buttons can have a "key" too.
- A lift is a block (or several: floor, walls, roof) made a func_lift.
  Draw it where it stands at the start and give it a "targetname".
  "distance" is how high it goes, in map units (32 are a metre), below 0:
  down. For several floors write all of them: 160; 320; 480
- Buttons send it off, their "target" is the name of the lift:
      beside the shaft  calls the lift to the floor the button is on
      in the lift       write the lift's name into its "lift" too, so that
                        it goes along. "floor" is where it sends the lift,
                        1 is the lowest. Empty: to the next floor
  Triggers and talks can send it off as well.
- The lift stops while she or an NPC is under it, or when a ceiling is
  right above her. Things that lie on it go along.
- A lamp with a "targetname" is switched on and off by every button,
  trigger or talk with that name as "target". "start" 0: off at the start.
  Write a lift's name into its "lift", and the lamp goes along with it.
- Saves remember unlocked doors, lifts and lamps.


MODELS AND FURNITURE
--------------------
Put models of your own into Maps\models, as GLB, GLTF or FBX (a folder of
that name next to the map works too). GLB is best, it has its textures
inside. Then place a "model" where it shall stand:

    file      name of the file with its ending, for example table.glb
    angles    three numbers: tipped forward, turned to the left, tipped
              sideways. 0 90 0 turns it a quarter to the left
    size      in percent
    solid     0 lets her and bullets go through it

- TrenchBroom shows the model itself, as big as in the game. Hammer++
  only shows a box.
- One metre in Blender is one metre in the game. What Blender's front view
  shows is the model's front. It stands on the point that is the middle of
  the scene in Blender.
- NPCs walk around it, or up on it if it isn't too steep.
- The same model many times costs little memory.
- An object in it whose name starts with NOCOL can be walked through,
  leaves for example. A material with wood, metal... in its name sounds
  like that, see BUILDING.
- Models don't move. Their windows break, see GLASS.

"furniture" is what the game itself has. Pick it in the list "name":
armchair, breakable crate, car, cardboard box, chair, computer, crate,
exploding barrel, locker, low chair, table. More of the game's furniture
isn't loaded in the arena, where custom maps are played.

- TrenchBroom shows it as plain boxes of the right size. The orange side
  is the front.
- It stands on its point, and can be pushed around as in the game. Only
  locker, computer and car stand fast.
- The computer and the car are only there to be looked at.
- With a "targetname" it only comes when a button, trigger or talk calls
  it.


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
                        that answer shows up, or a name that must have
                        been set off, see HER JOURNAL. Empty: it always does
    target              without answers: the talk that comes next
    takes               an item she hands over as it's said, for example
                        Medkit. Answers that lead to this talk only show
                        while she has one that isn't used up

Then write the name of the first one into "talk" of the npc. "title" is
what it's called while it talks. Such an NPC attacks nobody, whatever
"hostile" says, and other NPCs leave it alone, until she attacks it.

- The use key starts the conversation, in the game's own window.
- An answer can lead back to an earlier talk.
- A talk without answers shows (Continue), or (Leave) if none follows.
- What she has heard is remembered in saves. If none of the answers of a
  talk can be shown yet, she can only (Leave).
- A talk can also set something off, like a trigger: write the name of a
  door, an NPC, an item, a music or a sound into "target", and it
  happens as the NPC says it, or into target1 to target6, and it happens
  with that answer. The conversation is over then, unless a talk has that
  name too.
- In TrenchBroom, arrows show what leads where.
- NPCs can react to what she has done. Give several talks the same name
  (targetname), and write into them when they fit:
      needs    only if all of this has happened before
      unless   only if none of this has happened before
  These are the same names as in the journal, see HER JOURNAL, or the name
  of a talk she has heard. For example, with "hello" in the npc's "talk":
      hello    Can you help me?
      hello    You again?                  needs hello
      hello    Thank you for your help!    needs medkit returned; hello
  If several of them fit, the one with the most names in needs and unless
  is said. Give one of them neither, for when nothing else fits. This works
  in the middle of a conversation as well.
- Maps from Blender can't have this yet.


ACTIONS
-------
An "action" makes something happen to an NPC. Place it anywhere:

    targetname  its name: an answer, a button or a trigger with that
                "target" sets it off
    do          die: the NPC dies
                teleport: it is somewhere else from then on
                hostile: it attacks her, and its squad does, too
    npc         the "targetname" of the NPC. Empty: the one she is
                talking to
    to          for teleport: the name of an info_teleport_destination

For example, an NPC that dies after the last answer of a talk:
      talk    answer1 Goodbye., target1 poison
      action  targetname poison, do die

- While she is still talking to the NPC, it happens when they are done.
- An NPC with a "targetname" only comes when something calls that name. If
  nothing does, it is there from the start: so give one a name of its own
  to use it for an action.
- Who is put somewhere else stays there. With a patrol it walks on from
  there.
- Who is hostile now doesn't talk any more. Civilians and others who don't
  fight run away from her instead.
- NPCs who talk keep the peace with everybody. Once hostile, they also fight
  the factions they hate in the game: Bandits shoot civilians, for example.
- Who dies sets off its "death" as well. Others who see the body come to
  look, as in the game.


HER JOURNAL
-----------
Peripeteia has no missions to win or fail. Marie writes down what happens,
and any path is a path. So do your maps. Place these anywhere:

    journal  text        what she writes, in her own words
             targetname  the name that makes her write it. Empty: at the
                         start
             needs       only if all of this has happened before
             unless      only if none of this has happened before

- These set off a name:
      trigger, button  their "target"
      talk             its own name when she hears it, its "target", and
                       target1 to target6 with an answer
      npc              its "death": when it dies
      item             its "target": when she takes it, its "used": when
                       she has used it up, like food or a medkit
      note             its "target": when she has read it
  Several NPCs or items with the same name there count together: it is
  set off when all are dead, or when she has all of them.
- "used" is set off once she has no other item of that kind either: one
  medkit is as good as another.
- "needs" and "unless" can hold several names: job; medkit taken
- So one thing can be written in different ways. For example, when the
  trader dies ("death" trader dead):
      text    The trader is dead. Nobody waits for the medkit any more.
      targetname trader dead, unless medkit taken
      text    The trader is dead. I guess the medkit is mine now.
      targetname trader dead, needs medkit taken
- Answers in talks can depend on it as well: write such a name into
  needs1 to needs6.
- A map ends when she walks out of it: make the way out a
  trigger_changelevel. She can take it whenever she likes.
- Only for the last words of a whole story there is the "ending": a black
  screen with "title" and "text", when its "targetname" is set off. Then
  it goes to the main menu, or on to the map in "map". "delay" is how many
  seconds it waits, 3 if empty.
- Saves remember all of it.
- Maps from Blender can't have this yet.


NOTES TO READ
-------------
Place a "note". She reads it with the use key, in the game's own window.
Any key puts it away. After that it's on the Notes page of her journal.

    title       its name, also on the Notes page
    text        what it says; \n starts a new line
    prompt      what is shown when she looks at it. Empty: read
    look        paper: a sheet lying on what is below it
                wall:  a sheet on the wall behind it
                book:  a book lying on what is below it
    angle       where its upper edge points to. On a wall: away from it
    target      what it sets off when she has read it the first time: the
                journal, doors, NPCs, or an answer in a talk that needs it
    targetname  with one, it only comes when something calls that name

- Up to about 750 letters are shown as large as on the game's own papers.
  Longer texts get smaller letters, up to about 2500.
- Within a metre it finds the floor, table or wall by itself.
- Saves remember what she has read.


LOOT AND SHOPS
--------------
Things to search: give a piece of "furniture" some "items", or draw a
chest from blocks and tie it to the brush entity "func_container".

    items       what is in it. Several items: Medkit; 3x Beer
                (names as in the list of the item entity)
    title       what it's called
    target      what it sets off when she opens it the first time
    shop        Yes: she has to pay for what is in it, and can sell
                her own things there. Good for the computer: a vending
                machine

Traders: give an "npc" something to sell.

    sells       what it sells, written like items
    items       what is found on its body, besides its own things. This
                works for every NPC, so a soldier can carry a key

- An NPC that sells something but has no "talk" gets a short one by
  itself. With a talk of your own, let an answer lead to: shop
- "money" in worldspawn is what she starts with. When she comes from
  another map, she has her own.
- The prices are the game's own. A trader who is dead sells nothing.
- As in the game, a shop's window closes with its Close button.
- A crate that is shot to pieces drops what was in it.
- Saves remember what is in everything, also what she has put in.


HACKING
-------
Two things can be hacked: the piece of furniture "Computer", and every
func_button. Give it a password, and the use key opens the game's own
hacking window.

    password    what she has to type: letters from A to Z and digits.
                Several words come one after another
    target      what it sets off when she's in: a door, a lift, lamps...
    alarm       what it sets off when she has no tries left: guards who
                wait with that targetname, for example (may stay empty)
    tries       how many tries she has (empty: 2)
    time        how many seconds she has for one (empty: 2 for every
                letter, but at least 6)

- The window shows her the next key, so she can get in without knowing
  the password. Who has read or heard it is faster.
- Give the door itself the name in "target" and Locked: Yes.
- A button with a "key" and a password works with either: she has the
  item, or she hacks it. After that it's a normal button.
- Without tries it stays locked, as in the game. Leave her another way:
  a key, a hole in the roof, somebody who opens the door.
- Saves remember what she has hacked and how many tries are left.


GLASS
-----
A block with nothing but the texture starter\glass on it is a window.
Make it thin, about 2 units. Shots, blades, explosions, things thrown at
it and she herself, when she runs into it, break it.

- Guards see her through glass, and shoot through it. They hear it break.
- One hit is enough. For more, or to set something off, make the block a
  func_glass:
      hits      how many hits it takes, 0: it never breaks
      target    what it sets off when it breaks: an alarm lamp, guards
                who wait with that targetname, an entry in her journal
  Several blocks in one func_glass break together, a glass case for
  example.
- Your own textures work too: see-through PNGs, with glass in their name
  or in a folder called glass.
- NPCs walk around a window, and through the hole once it's broken. They
  only walk on glass that never breaks.
- In Blender and in models, a material with glass in its name makes
  windows. Each pane breaks on its own. Its alpha says how much it hides.
- Saves remember which windows are broken.


MUSIC AND SOUNDS
----------------
Put your songs into Maps\music and your sounds into Maps\sounds, as OGG,
MP3 or WAV. (Folders of these names next to the map work too.) WAV files
are much bigger. In the map, write the name of the file.

- One song for the whole map: "song" of the map itself (worldspawn).
- Music that changes with where she goes: draw a block around the area
  and make it a trigger_music. Its "song" fades in as she comes in and
  out as she leaves, and the song of the whole map is back. Without a
  "song" it's quiet in there. If two areas overlap, the one she came
  into last counts.
- Music for a boss fight: place a "music", give it a "targetname" and a
  "song". It starts when a button, trigger or talk calls that name, and
  plays wherever she is. For the fight:
      npc            targetname boss
      music          targetname boss, song fight, until boss
      trigger_once   target boss
  She walks into the trigger, the boss comes and the music starts. When
  all NPCs of the name in "until" are dead, it ends and the music of the
  area is back.
- Music for a talk: write the name of the "music" into the "target" of the
  first talk, and set its "conversation" to 1. It ends when they are done
  talking, whichever way.
- A "music" without a "song" ends the music that was set off before.
- A radio, a machine, a siren: place a "sound" where it comes from.
  "radius" is how far it's heard, 32 are a metre. "loop" 0 plays it only
  once, "start" 0 only when a button, trigger or talk calls its
  "targetname". A button switches it off again the next time.
- A radio with several songs: write them all into "sound", with ; between
  them, like: one; two; three. Every press of its button goes on to the
  next song, and after the last one the radio is off.
- With "Display soundtrack" on in the options, the game shows the name of
  a song when it starts, as it does for its own. Artist and title come
  from the file (in Audacity: Edit > Metadata), without them it's the name
  of the file. A radio shows it when it's switched on or to another song,
  if it has several songs or its file has a title.
- "volume" is in percent, "fade" how many seconds a song takes to come.
- The volume sliders in the options work for them: music for songs,
  effects for sounds.
- Saves remember which music and sounds are on. Songs start again from
  their beginning.
- A name that isn't in the folders can also be one of the game's own
  sounds, but only those that are loaded in the arena are there.
- Maps from Blender: an empty called "music mysong" is the song for the
  whole map, "sound radio" a sound that comes from there.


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
    furniture Table             a piece of the game's furniture
    light 10                    a lamp that reaches 10 metres
    sun                         the sun
    music mysong                the song for the whole map
    norain                      it doesn't rain in this map
    sound radio                 a sound that comes from here

The names of NPCs, items and furniture are those in the editors' lists
(the file TrenchBroom\Peripeteia\Peripeteia.fgd). An object whose name
starts with NOCOL can be walked through. For windows see GLASS.


YOUR OWN SKY
------------
Without one, a map has the red sky of the game's arena. For your own,
put a picture of it next to the map, as PNG or JPG. Two kinds work, the
mod sees by the shape which one it is:

- A panorama: one picture of the whole sky all around, twice as wide as
  high (4096 x 2048 is a good size). Its middle is north, its upper edge
  straight up.
- A cubemap: six squares in one picture, below one another or side by side
  (east, west, up, down, north, south), or laid out as a cross.

What to write where:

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
BepInEx\LogOutput.log says what: textures, models and songs that weren't
found, names that don't exist, broken brushes and in which line of the file.


UNINSTALL
---------
Delete the folder BepInEx\plugins\MapImporter. Your maps are in it, in
the folder Maps, and your saves in them, in the folder Saves: keep a
copy. The saves of the game itself aren't touched by the mod.


THANKS
------
The readers for .glb, .gltf and .fbx come from Shibsol's PeriImporter
(https://github.com/Shibsol/PeriImporter), used with their permission.
MP3 files are read by NLayer.dll, by Mark Heath and Andrew Ward
(https://github.com/naudio/NLayer), under the MIT License: see
NLayer-LICENSE.txt next to it.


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
0.9.0 - music that changes by area, music for fights, and sounds
0.9.1 - MP3 files work too
0.9.2 - radios with several songs, their button switches between them
0.9.3 - the game shows the names of the songs ("Display soundtrack")
0.10.0 - models of your own (GLB, GLTF, FBX), and furniture of the game
0.10.1 - NPCs whose first patrol point is where they stand never set off
0.10.2 - NPCs with a patrol stood still: they found no way
- leaves and fences of models are seen from both sides
0.11.0 - entries in her journal, and endings
- NPCs can set something off when they die, items when she takes them
- answers in talks can wait for something to happen
0.11.1 - in some languages the key on the ending's screen had two brackets
0.12.0 - doors and buttons that need a key
- lifts with as many floors as you like
- lamps that buttons, triggers and talks switch on and off
0.13.0 - the journal works like in the game: she writes what has happened,
  depending on what happened before, with nothing to win or to fail
- a trigger_changelevel without a map is a way out to the main menu
0.14.0 - NPCs can greet her in different ways, depending on what has happened
0.15.0 - NPCs can take an item from her in a talk
- items can set something off when she has used them up
- in some talks the wrong line followed when her answers changed
0.16.0 - notes she can read: papers, books and notices on walls
- they are kept on the Notes page of her journal
0.17.0 - furniture and chests to search, and items in NPCs' pockets
- traders and vending machines, and money to start with
0.17.1 - lockers and cardboard boxes were gone after loading a save
- metal keys were too dark to be seen in pockets and containers
0.18.0 - computers and panels she can hack, with the game's own hacking
0.18.1 - a few marks of bullets and steps stayed orange
0.19.0 - windows to see through and to break, glass in models too
0.19.1 - marks of bullets and steps in dirt no longer vanish after loading
0.20.0 - squads: hurt one of them, and all of them attack her
- doors can have a sound of their own
- maps without rain
- many PNG textures showed no bullet holes: those saved with transparency
0.20.1 - TrenchBroom could not read the list of NPCs, items and doors:
  copy the TrenchBroom folder again
0.21.0 - actions: an answer, button or trigger lets an NPC die or puts it
  somewhere else
- music that ends with the conversation
0.21.1 - skies made of six squares (cubemaps) work, too
0.22.0 - notes: "prompt" is shown instead of "read"
- an ending said "Press None" when the use key's first place in the
  options is empty
0.23.0 - doors: with "sound_stop" the sound ends when the door stops
0.23.1 - with some translations of the game an ending could not be left
0.24.0 - actions: "hostile" makes an NPC and its squad attack her
0.25.0 - NPCs: "weapon" gives them another gun than their own
