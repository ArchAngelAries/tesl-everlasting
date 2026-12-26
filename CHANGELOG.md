# Changelog

## 1.0.13 — Puzzles that start right, story opponents with fitting decks, and card fixes

- **Puzzles:** seven puzzles now start with their right magicka and health (before: 1 magicka and the default health):
  Arcanaeum Librarian, The Bigger They Are, Expert Opinion, Mobilized for War, Powering Up, Empress's New Recruits and
  Battle Hardened. Corrected starting values:
  Sun-in-Shadow (opponent health 14), Telvanni Initiation (7 magicka), Unite the Houses (40 magicka), Morag Tong
  Aspirant (12 magicka) and Seeking Trouble (3 runes for you).
- **Retry:** in story battles and puzzles, Retry starts the battle again. A battle you have already won keeps its
  rewards and ending.
- **Story opponents:** the game's files hold no card lists for most story opponents' decks. Those decks are now rebuilt
  only from cards of their story's time, and from the creature type their name gives where there is one (the Tangled
  Web opponent plays Spiders). They are still rebuilt decks, not the original lists.
- **AI opponents:** the AI now also plays Betray cards, cards that open a choice, and cards with a hidden target. It
  counts the cards it would lose to its own discard effects, and it plays Rising of Bones.
- **Covenant Oathman:** you choose the item in your hand that gets +2/+2 again; the 1.0.12 stand-in, which picked
  the most expensive item for you, is gone.
- **Dark Rift:** its fifth use summons the Storm Atronach. Other supports with an after-use effect (Skyforge, Craglorn
  Scavenger and others) now count the use only after it has finished.
- **Hannibal Traven:** actions you cast while he is in play are now his to cast again with his Last Gasp.
- **Zoo lane:** a creature that turns into an Animal in a Zoo lane runs its own Summon first, then the Animal's.
- **Mushroom Tower:** an action played from your hand is offered Betray.
- **Solo Arena:** without enough tickets or gold, the game opens the ticket page instead of a connection error.
- **Mod cards:** a mod card made without a picture shows a blank picture instead of another card's.
- **Source install:** Enable-Offline.ps1 and Launch-Offline.ps1 now copy the data folder beside the plugin, as the
  release zips have it.

## 1.0.12 — Fixes for matches that could not go on, and for cards that did not show

- **Mobilize:** a Recruit summoned by an item with Mobilize now appears in its lane, for you and for the AI, and you
  can target or sacrifice it.
- **Covenant Oathman:** its Summon no longer stops the match. For now the game gives +2/+2 to the most expensive item
  in your hand itself, instead of asking you to choose one.
- **Skyforge:** after its third use it turns into Underforge again.
- **Ring of Magicka:** in Practice matches the ring of the player who goes second is shown from the start.
- **Staff of Ice and Quicksilver Crossbow:** their Summon shows their own text, and the wielder is no longer offered
  as a target.
- **Mod cards:** when a mod card changes from unique to non-unique, your collection gets the extra copies. On the first start after updating, mod cards you own fewer copies of than a full playset are filled up once.

## 1.0.11 — Stats that update at once, a tutorial choice, and stronger AI opponents

- **Board updates at once:** when a creature dies in combat, the stats its death changes (Vastarie's power, for example)
  and the discard of an item it held now show straight away, instead of after your next action.
- **Supports:** the uses left on a support update as soon as you activate it.
- **New profiles:** the first start asks whether to play the tutorial or skip it.
- **Sword of the Inferno:** its Summon asks for the other creature, and the wielder deals 2 damage to itself and to it.
- **Dres Spy, Scout's Report and Studious Greybeard:** after you choose Discard, the card they showed leaves the screen.
- **F10 menu:** the arrows of the deck and discard pile pickers move to the next different card, and the label shows how
  many copies there are.
- **Cards:**
  - Graveyard, Reanimation and Inner Fire react to a death in their own lane, on either side;
  - Sweet Roll, Test the Poison, Alisanne Dupre, Brotherhood Sanctuary and Weeding the Garden react when they slay;
  - Telvanni Catspaw draws 2 when it is sacrificed;
  - Zaria's Poison stays where its effect puts it;
  - an item's Last Gasp works when the item is discarded;
  - auras that work from your hand now apply from your hand;
  - the Oblivion Gate keeps its shackle effect;
  - Siege of Stros M'Kai, Morokei and Seht's Masterwork see a deck with no duplicates as one;
  - cards that check whether an action deals damage now read it correctly.
- **Zoo lane:** a creature changed by the Zoo shows the Zoo effect.
- **Animations:** spells and abilities start their animation at the card, not at the lane icon.
- **Rewards:** a reward with two decks opens each deck on its own, and a Solo Arena reward pack shows the pack.
- **Premium cards:** premium copies in a saved deck play as premium in the match.
- **AI opponents** play and use supports, judge removal, items and stat changes better, defend when their health is
  low, and arena opponents bring more varied decks.
- **Mods:** mod cards can have the premium look with moving textures, a mod story can show its own picture behind its
  episode screen, and mod files must stay inside the mod's folder.

## 1.0.10 — Exalt, Assemble, Wax and Wane, and slain creatures that leave the board

- **Exalt:** playing an Exalt card from your hand now offers to Exalt it when you have the magicka for it, or when you
  are 1 short and can use the Ring. Confirm pays and Exalts; Cancel plays the card without Exalting it.
- **Assemble:** playing a Factotum opens the Assemble choice, and the chosen bonus goes to that Factotum and to the
  Factotums in your hand and deck.
- **Wax and Wane:** a creature you play now gets its own Wax or Wane on the right turn.
- **Slain creatures leave the board before the effects their deaths caused:** Mulaamnir's chain no longer offers a
  creature it has already slain, Night Talon Lord summons the slain creature, and Dawnbreaker banishes a slain Undead.
- **Varen Aquilarios and The Ultimate Heist:** Varen gives 5 health instead of a card when one of your runes breaks, and
  The Ultimate Heist steals the card from the rune it destroys.
- **Solo Arena:** you can choose any opponent you haven't beaten yet; the boss opens once the others are beaten.
- **Arena opponents:** in Solo Arena and Versus Arena, each opponent on the table now shows the portrait of the opponent
  you face in its match (before, the portrait could be another opponent's). A run already in progress is corrected when
  you open it.
- **Matches start sooner:** a match now starts about 3 seconds sooner, in every mode.
- **Cards that react to an enemy rune breaking:** Dawnstar Healer, Relentless Raider, Ulfric's Housecarl, Moonstone
  Relic, Widow Daedra and Haafingar Marauder now react when an enemy rune breaks, and no longer react for the wrong
  player. The story cards Uther Nere and Forelhost Poison, and Crime Spree's rune task, follow the same rule.
- **F10 match cheats:** a new picker takes a card you choose from your deck into your hand.
- **Bone Bow:** the target arrow now starts at the creature holding the bow.
- **Mods:** art of new mod cards is framed correctly on the board.
- **Decks:**
  - a deck that lists a card twice opens again;
  - deleting a deck removes only that deck;
  - a deck save that fails keeps your decks and your changes, so you can try again;
  - a deck with a missing card can still be played when it has enough real cards for the mode.
- **AI opponents** no longer use the Ring and then end their turn without playing, and they play Exalt cards and
  Exalt them.

**Changed, not confirmed for the original game**

- Exalt is offered only when the card is played from your hand, not when it is played from a Prophecy or put into play
  by another card. If you cancel, the card is played as not Exalted.
- A creature that dies in the same fight as the creature it slays keeps a Slay that works from the discard pile (card
  draws, damage, summons) and loses one that needs it on the board (bonuses to itself, Jiub's change into Saint Jiub).
- Last Gasp lane damage (Firepot Spider, Blastbones) and Prized Chicken's Villager now happen before the next battle
  choice.
- Health gained from a rune break doesn't save a rune the same hit already reached, and The Ultimate Heist with Varen
  Aquilarios on the same rune gives 5 health and no card.
- Crime Spree's rune task is not counted when a rune is broken by damage that no card dealt.

**Known problems**

- The AI always Exalts when it can, and doesn't weigh Wax or Wane when it chooses a play.
- AI opponents' emotes show their text without a voice when the opponent has no voice of its own (as in 1.0.8).
- The AI doesn't Silence a creature whose only bonus is higher power or health.

**Not tested:** most of the changes above were checked in automated tests and hidden test matches, not in long play by
hand. Not checked at all: premium mod cards on the board, creatures played from Prophecy with Wax or Wane, the AI's own
Wax and Wane plays, and The Ultimate Heist when the stolen card is a Prophecy or when no rune is left. The story cards
Uther Nere, Forelhost Poison and Crime Spree were checked by engine tests only, not in their story battles.

## 1.0.9 — decks that stay playable, matches that start, items that work

- **Decks after "Make all owned cards premium" (F10):** premade and saved decks could become unusable after pressing it.
  The button now moves your decks to the premium copies too. If your decks were already broken by an earlier version,
  press the button once more after updating and they are playable again.
- **Matches start when the usual local port is taken:** if another program holds the port a match normally uses, the
  match now uses the next free port, or one Windows picks, instead of failing to start.
- **Discarded cards leave your hand:** a card discarded from the hand (for example by Cornerclub Gambler) no longer stays
  floating in the hand.
- **Item Summons work again:** Throne Aligned now Shackles its wielder, and Bone Bow lets you Silence another creature.
  The same repair makes the Summons of Assassin's Bow, Dragon Priest Mask, Ebonthread Cloak, Embassy Disguise, Enchanted
  Ring, Horse Armor, Ring of Imaginary Might and Sixth House Amulet do what their text says.
- **Mods:** item cards made from those items now do what their text says too.

**Known problems**

- Bone Bow's target arrow starts at your hero instead of the creature holding the bow. The Silence itself works.
- Exalt, Wax and Wane, and Assemble don't happen when their cards are played.
- AI opponents' emotes show their text without a voice when the opponent has no voice of its own (as in 1.0.8).

**Not tested:** the changes above were checked in automated tests and hidden test matches, not by playing by hand.

## 1.0.8 — mod game modes and screens in the game's own menus

- **Game modes from mods** are in Play > Solo Play > Game Modes. With no mods installed, nothing there changes.
- **Mods can add their own menus and screens** that open from the game's menus, with its own look, sounds and Back button.
- **Titles from mods** appear in your profile with the game's own titles.
- **Mod card sets** have their own icon in the collection's set filter.
- AI opponents speak an emote only in their own avatar's voice. Otherwise the emote shows its text without a voice.
- Northpoint Captain, Wild Spriggan, Conjuration Scholar, Inspiring Soldier and Ancestral Dead put their creature in the other
  lane when their own lane is full, as in the original game.
- Mod game modes: a Jail lane is only a Jail lane, so its play limit applies, and the lane divider lines up when the lanes
  hold 2 and 6 creatures.
- Turning on "Stories cost gold" no longer locks a story act you have already started.

## 1.0.7 — creatures that land, one attack at a time, stories that finish

- **Loyal Housecarl and seven other creatures reach the board:** playing a creature whose Summon picks a target could apply
  its effect while the creature itself vanished or stayed floating above the board. Loyal Housecarl, Skinned Hound,
  Ashlander Zealot, Cliff Hunter, Skyborn Dragon, Leaflurker, Back-Alley Footpad and Gloomlurker now land first and then ask
  for their target (with Cancel), as in the original game, also when played as a Prophecy. The AI uses their Summons again.
- **Prophecy creatures and full lanes:** dropping a Prophecy creature on a full lane no longer leaves you stuck. You can
  choose one of your creatures there to replace, as when you play a creature from your hand.
- **Cards you must play** (from Altar of Spellmaking or Siege of Stros M'Kai) no longer stop the match, for you or the AI,
  when a lane or your support board is full or the card has no legal play.
- **Reconstruction Engine:** using its ability no longer stops the match.
- **Replacing a creature with a Last Gasp in a full lane:** the creature you play now arrives when you replace Deathless
  Draugr, Deshaan Avenger, Sadras Agent, Tazkad the Packmaster or Inspiring Stormcloak. If their lane is full, the Last Gasp
  creatures go to the other lane if it has room (Inspiring Stormcloak's don't).
- **Nine cards** now use restored rules that earlier downloads left out: Gladiator Arena, Grim Champion, Staff of Ice,
  Waiting Generator, Quicksilver Crossbow, Skeletal Mage, Bone Armor, Illicit Butcher and Dragonplate Armor.
- **Solo Arena** boss matches start again. So do Practice and Arena matches against two AI decks that had no name.
- **Decks:** a deck made only of a mod's cards is no longer deleted automatically while that mod is off.
- **Attacks play once:** a creature that survived its attack could lunge a second time on screen. Each attack now plays
  one attack animation.
- **Attacks that lose their target:** a creature no longer stays floating above the board when its attack target is
  destroyed before the hit.
- **Betray:** playing a Betray card and sacrificing a creature no longer freezes the game: the replayed card now appears
  and can be played. A Prophecy drawn while a Betray is waiting (for example when Blood Sacrament breaks a rune) can be
  played or kept, and the Betray then continues.
- **Grim Champion and Waiting Generator** now react to a creature's death in their lane when they are in the right lane
  too.
- **Eager Torturer** gets its bonus when you sacrifice a creature: for Betray, through a card's effect, or to make room in
  a full lane.
- **A New Era** works when creatures have items: every creature is shuffled into your deck and the items go to their
  owners' discard piles.
- **Smoother animations:** cards drawn together and other effects of the same event now animate together instead of one
  after another with short pauses.
- **Mentor's Ring** gives its wielder's keywords to each other friendly creature.
- **Bewildering Speed and other lane swaps** no longer lose a creature, which could end a match with an error later.
- **Stories:**
  - The Fall of the Dark Brotherhood: the Jail Guards battle (where an imprisoned criminal keeps your opponent from losing)
    ends normally when it should.
  - The battle you choose in a story's dialogue (such as playing as Laaneth or Swims-At-Night in Return to Clockwork City)
    is remembered, so the next episode no longer stays on its first line.
    In profiles from earlier versions, where that choice wasn't saved, the first option is filled in only if the missing
    choice stops a later battle from starting. Your profile is backed up first.
  - Return to Clockwork City: Sotha Sil, Dagoth Ur, Almalexia and The Heart of Lorkhan (Normal and Master) and Mecinar
    (Master) start with health, runes and magicka values that match recordings of the original game.
  - Isle of Madness: the finale no longer freezes when Sheogorath's Wrath must be drawn and played.
  - Isle of Madness: the memory battles Imperial Training and Worm Cult Initiation (Normal and Master) and The Tragedy
    (Normal) start with health and magicka values taken from recordings and guides of the original game.
  - The puzzle Telvanni Initiation starts with the magicka shown in a recording of the original game.
  - Creatures and supports that start a battle on the board no longer use their Summon ability twice. This affects
    battles in Clockwork City, The Fall of the Dark Brotherhood and Isle of Madness, three puzzles, and some arena battles.
- **Story reward scrolls:** once an Elder Scroll opens, its roller and paper no longer cover the cards, gold, soul gems,
  tickets, decks or titles inside.
- **Profile > Collection** shows how much of each set and rarity you own instead of 0% (GitHub issue #3).
- **More offline cheats (F10, offline only):** rewards x2/x5/x10 for match XP and daily quests, +1 or +10 levels, complete
  or reroll your daily quests or get a new one now, +5 packs of any set, unlock all titles and card backs, make all owned
  cards premium, free arena entry, reroll an arena draft pick, unlock Master mode in every story. The Win cheat now also
  ends battles that block a normal win.
- **For expansions and mods:** daily quests from an extension (such as lore dailies) can use the game's own Daily Quests
  window, with today's choice of two, Skip and rewards on the normal reward screen.
- The F10 menu fits its window and can be resized.
- AI opponents no longer emote during story and tutorial battles.

## 1.0.6 — the tutorial plays through, Bethesda.net installs start

- **The tutorial no longer gets stuck after the third chapter:** a closed window left behind in the game's window list made
  PLAY and the tutorial's next step do nothing. Closed windows are now cleared out, and The Forgotten Hero plays from the
  first chapter to the finale, with the store, card pack and Daily Quests steps in between. Thanks for the report on GitHub
  (issue #1).
- **Story reward scrolls show their rewards:** an Elder Scroll now opens only for rewards it can show. Other rewards wait
  for the normal reward screen, every scroll opens with its cards, gold, gems, packs, decks or titles, Continue always moves
  on, and a new title is announced once. Rewards with no contents are added quietly instead of opening an empty scroll.
- **Bethesda.net installs (such as TESL Reborn's) start offline:** loading no longer stops at about 90%. That version of the
  game signs in differently and its game files differ slightly from the Steam version; both are handled now.
- **No disconnect after an hour away:** the game no longer disconnects offline after an hour without input, which left it
  unable to continue.

## 1.0.5 — faster start, changed cards

- **No more getting stuck on a reward screen:** if a reward cannot be applied, the game now logs it and moves on instead of
  showing the same (empty) reward again forever, and saving your profile falls back to a plain copy if Windows refuses
  the normal save. Thanks for the report on GitHub (issue #1).
- **Smoother start:** the longest freeze while the game starts went from about 3.4 seconds to under 0.6 seconds with
  several mods enabled. Mod cards are prepared while the game is still loading, and the remaining start-up steps no
  longer run all at once.
- **For modders: change an original card in place.** A mod can now change any original card (cost, power, health,
  name, text, rarity and abilities). Every deck that holds the card plays the changed version. Like all gameplay mods,
  changes apply to offline play only. Made with TESL Forge 1.0.2.
- **For modders: arena drafts.** A mod can keep its cards out of Solo and Versus Arena drafts, or keep out single cards.
  By default mod cards join the drafts like official cards.

## 1.0.4 — story rewards in their own books

- **Story rewards arrive as the game shows them:** rewards from The Fall of the Dark Brotherhood, Return to Clockwork City
  and Isle of Madness now come in each story's own reward book. The Forgotten Hero keeps its Elder Scroll. Thanks for
  the report on GitHub (issue #1).
- **For expansions:** event battles play the deck the event names (the event's own deck, or a premade deck the player
  picked), not the player's first saved deck.

## 1.0.3 — titles announced, lighter mod art

- **New titles are announced:** when you earn a title, the reward screen now shows it ("New Title Earned" with its name and
  description). Before, earned titles were added to your profile without being shown. Story choice titles, such as The
  Kingslayer or The King's Protector, appear when the chapter ends.
- **Mod card art uses less memory:** card art from mods is loaded GPU-compressed with mipmaps, about a quarter of the memory,
  and stays sharp when cards are drawn small.
- **For modders:** mods can read the player's profile name (for example for their own leaderboards).

## 1.0.2 — more titles, quieter creatures

- **45 more titles can be earned offline:** the card titles such as The Golden, The Mastermind, The Dawnbreaker, The Forger,
  The Engineer and The Archmage, the Isle of Madness, Alliance War, Moons of Elsweyr and Jaws of Oblivion card titles, and
  The Lone Warrior, The Pastry Chef, The Scrupulous, The Ironic, The Troublemaker, Pact Warleader, Imperial Tactician,
  Covenant Armsmaster, Servant of Destruction and The Artist.
- **Creature opponents no longer talk:** wolves, spiders, mammoths, Dwemer constructs, dragons and other creatures don't
  emote with a borrowed person's voice any more.
- **For modders:** TESL Forge can now preview a card's deck-list row as the game draws it.

## 1.0.1 — fixes

- **Pure-Blood Elder** works: "When you gain max magicka, double the amount you gain" now doubles the magicka you gain each
  turn, as in the original. Before, the match could stop at the start of a turn while it was in play.
- **Stealing an equipped creature** (for example with Miraak, Dragonborn) works: the creature's items come with it, as in the
  original. Before, the match could stop.

## 1.0.0 — first public release

The Elder Scrolls: Legends, playable offline against the in-game AI, with nothing from the original servers needed.

- **Every card plays with its full rules:** all 1,718 cards, including Prophecy, runes, lanes, Betray, Exalt, Consume,
  Plot, Assemble, Mobilize, Invade, Treasure Hunt, double cards, Slay and linked cards.
- **The whole game offline:** the stories (Normal and Master), puzzles, Solo and Versus Arena, ranked and casual play
  against the AI, quests, rewards, levels, titles, the store (packs, premade decks, card backs, story acts for gold) and
  card crafting.
- **F10 menu:** graphics options and quality presets, window mode, and offline-only cheats (currency, unlock all cards and
  decks, free deck building with any number of copies, and in-match magicka, draw, heal, win, Beast Form, rune restore, healing the opponent and taking a card back from
  your discard pile).
- **Mods made with TESL Forge:** new cards, decks, avatars, card backs, boards, music, sounds and voices, game modes,
  stories, AI opponents, card packs, translations and remastered art.
- **Works beside TESL-Reborn:** with Reborn installed the game starts online and only local visual and audio mods are
  used; the F10 menu switches between online and offline. Cheats and gameplay mods never work against other players.
- Anti-aliasing is never fully off (2× minimum): without it some story scenes drew a black table.
