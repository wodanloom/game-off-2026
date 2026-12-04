# Hand Edits → rule tree lines

102 rows with a NEW LINE: same 1, match 87, not found 11, several in entry 3

## Ch1_Princess.json

| Ref | Entry | Part | Speaker | Current | New | Where | Status |
|---|---|---|---|---|---|---|---|
| S01.01 | Prn_TakesSeat | Before (autosay) | Princess | ... | ... |  | same |
| S01.02 | Prn_TakesSeat | Before (autosay) | Princess | Getting bored... | Huh. Bon, ben. | before[2] | match |
| S01.03 | Prn_TakesSeat | While walking (autosay) | Princess | Mine now. | Oh! Duchess, ma belle! | walking[0] | match |
| S01.04 | Prn_TakesSeat | Hushed mutter (loops) | Princess | ...so, Duchess... | ...spécimens... | talk.hush.lines[0] | match |
| S01.05 | Prn_TakesSeat | Hushed mutter (loops) | Princess | Duchess tell me about that handsome <wiggle>squire</wiggle> | ...Commander... <wiggle>flirt?</wiggle> | talk.hush.lines[2] | match |
| S01.06 | Prn_TakesSeat | Talk PD01 (with [Q]) | Princess | Is this seat warm from him or the fire? | Such interesting, uh- <i>spécimens</i> this night, eh? | talk.lines[0] | match |
| S01.07 | Prn_TakesSeat | Talk PD01 (with [Q]) | Duchess | <wiggle>Both</wiggle>, darling. Sit. | You said it, dear. Interesting <i>special men</i> indeed! | talk.lines[1] | match |
| S01.08 | Prn_TakesSeat | Talk PD01 (with [Q]) | Princess | Uhhg... | This man with the <i>champignon</i> hair... | talk.lines[2] | match |
| S01.09 | Prn_TakesSeat | Talk PD01 (with [Q]) | Princess | I'd rather not, he gives me the <swing>creeps</swing> | He is... <i>un flirt</i> of yours? | talk.lines[3] | match |
| S01.10 | Prn_TakesSeat | Talk PD01 (with [Q]) | Duchess | Haha | The Commander? Hahahaha, ew. No. | talk.lines[4] | match |
| S02.01 | Prn_Column | Hushed mutter (loops) | Princess | ...mmm they seem intresting... | ... what fun costume... | talk.hush[0] | match |
| S02.02 | Prn_Column | Talk PI01 (with [Q]) | Princess | Sooo Monsieur, what do you do here. | So... What does an <i>Inquisiteur</i> actually do? | talk.lines[0] | match |
| S02.04 | Prn_Column | Talk PI01 (with [Q]) | Inquisitor | You know inquisitor things... | You know. Inquisitor things... | talk.lines[2] | match |
| S02.08 | Prn_Column | Talk PI01 (with [Q]) | Princess | What things?? is that why you wear such a tight outfit | And this costume, is it comfortable for choppings? | talk.lines[6] | match |
| S02.09 | Prn_Column | Talk PI01 (with [Q]) | Princess | It doesn't look bad, not a tiny bit. | Is it not a little… <i>trop juste</i>, no?  | talk.lines[7] | match |
| S02.10 | Prn_Column | Talk PI01 (with [Q]) | Princess | But in such prosperous kingdom, wouldn't the bestow you with something more... | Would it not be better to chop with... comfortable clothes? | talk.lines[8] | match |
| S02.11 | Prn_Column | Talk PI01 (with [Q]) | Princess | <wiggle>Glamorous</wiggle> | I can suggest this to your King. A bigger budget for uniforms! | talk.lines[9] | match |
| S02.15 | Prn_Column | Talk PI01 (with [Q]) | Inquisitor | It expired 5 days ago | It expired 5 days ago. | talk.lines[13] | match |
| S02.16 | Prn_Column | Talk PI01 (with [Q]) | Princess | ... Oh. How... | Oh. How- | talk.lines[14] | match |
| S02.17 | Prn_Column | Talk PI01 (with [Q]) | Princess | Audacious of you sir | -audacious of you, monsieur inquisiteur. | talk.lines[15] | match |

## Chapter2_Overrides.json

| Ref | Entry | Part | Speaker | Current | New | Where | Status |
|---|---|---|---|---|---|---|---|
| S03.01 | I_DoorFree_Ch3 | Muttering (loops) | Inquisitor | ...walk away, fool... | ...stupid...liar... |  | not found |
| S03.05 | I_DoorFree_Ch3 | Talk CK05 (with [Q]) | Inquisitor | He talks about bread, then drinks it away. Nothing ever shifts. | He talks about wealth, then drinks it away. Nothing ever shifts. |  | not found |
| S03.06 | I_DoorFree_Ch3 | Talk CK05 (with [Q]) | Inquisitor | I've jailed a hundred hungry people for a crown that never moves. Somebody has to... | The man from whom I stole this outfit only ever punished the meek! |  | not found |
| S03.07 | I_DoorFree_Ch3 | Talk CK05 (with [Q]) | Inquisitor | Give me one reason he's worth saving. | A king that's never walked on the streets doesn't deserve to rule over them! |  | not found |
| S04.05 | Q_S2_Ch2 | Talk SL02 (with [Q]) | Queen | Everyone, if you please. Please stay where you are. | I don't know how to say this.... Our king- my beloved... | body[0].do[0].hush.lines[0]; talk.lines[0] | several in entry |
| S04.06 | Q_S2_Ch2 | Talk SL02 (with [Q]) | Queen | The King went to work on his speech. Alone. | He was tinkering with his speech... He was so exicted, and someone- | body[0].do[0].hush.lines[1]; talk.lines[1] | several in entry |
| None | None | None | None |  | -a monster! They must have broken into his chamber, and- Oh, my darling! |  | not found |
| S04.07 | Q_S2_Ch2 | Journal note | None | the King was alone | The King got an unwanted visitor |  | not found |
| S04.08 | Q_S2_Ch2 | Journal where | None | He retired to his chambers, and the court went dancing. | Someone broke into the King's chamber during the dance. |  | not found |
| S04.09 | Q_S2_Ch2 | Talk SL02 (with [Q]) | Queen | He won't be giving it. He won't be doing anything, ever again. | I'm afraid our King won't be addressing the court tonight... Or ever again. | body[0].do[0].hush.lines[2]; talk.lines[2] | several in entry |
| S04.10 | Q_S2_Ch2 | Talk SL02 (with [Q]) | Knight | I should've been at his door. I'm always at his door. | My beloved... I should have been with you! | talk.lines[3] | match |
| S07.01 | Q_AfterConfession | While walking (autosay) | King | Godspeed | Don't have too much fun without me! | walking[0] | match |
| S07.02 | Q_AfterConfession | While walking (autosay) | Knight | Woah that wasn't bad | Woah, that wasn't bad at all. | walking[1] | match |
| S07.03 | Q_AfterConfession | While walking (autosay) | Queen | Such a wonderful man | He's a wonderful man. | walking[2] | match |
| S08.01 | K_Blessed_Ch2 | Said aloud (autosay) | King | I need some time to work on my speech | I'll need to do heavy rewrites for my address. | body[0].do[0].auto.lines[0] | match |
| S08.02 | K_Blessed_Ch2 | Talk KJ01 (with [Q]) | King | Hi jester | Jester, lad! Hello. | talk.lines[0] | match |
| S08.03 | K_Blessed_Ch2 | Talk KJ01 (with [Q]) | King | Your performance last fall | You're- you're probably not called "Jester", that would be silly. | talk.lines[1] | match |
| S08.04 | K_Blessed_Ch2 | Talk KJ01 (with [Q]) | King | Tell me how did you have time to write such magnum opus | Apologies, I vow to remember my subjects' names from now on. | talk.lines[2] | match |
| S08.05 | K_Blessed_Ch2 | Talk KJ01 (with [Q]) | King | ... | Or my name isn't Sabatián Lopezio The Third. | talk.lines[3] | match |
| S08.06 | K_Blessed_Ch2 | Talk KJ01 (with [Q]) | King | I see a quiet guy | What, did you think my name was just "King"? | talk.lines[4] | match |
| S08.07 | K_Blessed_Ch2 | Talk KJ01 (with [Q]) | King | After these reforms more people will have time to do what they're passion divulges | It seems we're more alike than you thought! | talk.lines[5] | match |
| S09.01 | K_OnYourSide | Said aloud (autosay) | King | I need some time to work on my speech | What? I grew up a thatcher's son! Ended up on the throne through a whacky series of misadventures. | body[0].do[0].auto.lines[0] | match |
| S09.02 | K_OnYourSide | Talk KJ02 (with [Q]) | King | Oh no | It was a whole "Pauper and Prince" situation. Crazy, I know. | talk.lines[0] | match |
| S09.03 | K_OnYourSide | Talk KJ02 (with [Q]) | King | I'm on your side | The King is People | talk.lines[1] | match |
| S10.01 | CALL2 | Line (said once) | Devil | Something's wrong. The Queen wants everyone at the throne. Go! | You'll want to hear what the Queen has to say. It sounds wonderfully tragic. | lines[0] | match |

## Chapter3_Speech.json

| Ref | Entry | Part | Speaker | Current | New | Where | Status |
|---|---|---|---|---|---|---|---|
| S11.01 | K_S3_Ch3 | Talk SL04 (with [Q]) | King | Friends. I drank because nothing here could change. I was wrong. Watch. | Friends. I drank because nothing here could change. Or so I said to myself. | talk.lines[0] | match |
| S11.02 | K_S3_Ch3 | Talk SL04 (with [Q]) | King | By royal decree, tonight the bread tax ends. Who owns the oven pays, not who kneads. | By royal decree, tonight the bakeries become property of the state. Who owns the oven pays, not who kneads. | talk.lines[1] | match |
| S11.03 | K_S3_Ch3 | Talk SL04 (with [Q]) | King | The church's reserves become grain. No one is ever jailed for being hungry again. | The church's reserves become grain. My inquisitor will jail the greedy, not the needy! | talk.lines[2] | match |
| S11.05 | K_S3_Ch3 | Talk SL04 (with [Q]) | King | And once a year, you all vote on whether I keep this hat. | And once every corrupt council member is behind bars, you all vote on whether I keep this hat. From this throne you all looked small. Tonight I stand with you, and we shift. | talk.lines[4] | match |
| S11.06 | K_S3_Ch3 | Talk SL04 (with [Q]) | King | From that throne you all looked small. Tonight I stand with you, and we shift. | It took the perseverance of our brilliant treasurer along with our cunning chancellor. The courage of my sexy beloved, and my sexy best friend... And one nosy Jester. But I see things clearly now.  | talk.lines[5] | match |
| S11.07 | K_S3_Ch3 | Talk SL04 (with [Q]) | King | I love you all. Even you. I'll be here, awake, to see it through. | I- I love you all! Even you, Commander. Just stop being such a weirdo. | talk.lines[6] | match |
| S13.02 | Du_SpeechG_Ch3 | Talk SPG-Du (with [Q]) | Duchess | A vote! I do love a boat. And everybody's in love, too! | I liked the bit about loving us all. | talk.lines[0] | match |
| S13.03 | Du_SpeechG_Ch3 | Talk SPG-Du (with [Q]) | Duchess | Well. That darling young woman from a faraway land... The Princess is still single. | Does that mean the court is a polycule now? | talk.lines[1] | match |
| S14.02 | Co_SpeechG_Ch3 | Talk SPG-Co (with [Q]) | Commander | Elections? Bro. I'm running. Platform: banners. | Elections? Bro. I'm running. Platform: vino for all. | talk.lines[0] | match |
| S14.03 | Co_SpeechG_Ch3 | Talk SPG-Co (with [Q]) | Commander | No more wine runs, baby. Premium retirement. | Egalitarism Plus, baby! | talk.lines[1] | match |

## Forgiveness_Inquisitor.json

| Ref | Entry | Part | Speaker | Current | New | Where | Status |
|---|---|---|---|---|---|---|---|
| S20.03 | T_PitchOK_Inquisitor | Talk CB08B (with [Q]) | Treasurer | Forty-one crowns, Sire, and no plan but mine. | Forty-one crowns, Sire, and no plan, but mine. | talk.lines[1] | match |
| S20.04 | T_PitchOK_Inquisitor | Talk CB08B (with [Q]) | Treasurer | The kingdom has no money. | If you read it- | talk.lines[2] | match |
| S20.05 | T_PitchOK_Inquisitor | Talk CB08B (with [Q]) | King | Gracious Goodness. How long has this been going on? | I will, and I promise I will make excuses no longer. | talk.lines[3] | match |
| S20.07 | T_PitchOK_Inquisitor | Talk CB08B (with [Q]) | Chancellor | It's always been that way, Your Majesty. That's the trouble. | Your majesty, many in the council own bakeries. | talk.lines[5] | match |
| S20.08 | T_PitchOK_Inquisitor | Talk CB08B (with [Q]) | King | Then it goes in my speech. Let the council clutch their pearls. | Then they will not enjoy the speech I am preparing. | talk.lines[6] | match |
| S20.10 | T_PitchOK_Inquisitor | Talk CB08B (with [Q]) | King | Excuse me? did you say anything sir... | Did you say something, my friend? | talk.lines[8] | match |
| S20.11 | T_PitchOK_Inquisitor | Talk CB08B (with [Q]) | Inquisitor | Just that uhmm... the council will never allow it. And people can't afford... | I didn't- I mean- Won't there be trouble? | talk.lines[9] | match |
| S20.12 | T_PitchOK_Inquisitor | Talk CB08B (with [Q]) | King | You don't have to worry the king is tha king for a reason. | You don't have to worry. The king is so for a reason. | talk.lines[10] | match |
| S20.13 | T_PitchOK_Inquisitor | Talk CB08B (with [Q]) | Inquisitor | ... riiight <size=75%>he's never lived in reality</size> | ... riiight <size=75%>he'd never dirty his boots.</size> | talk.lines[11] | match |
| S21.01 | I_Excuses | Before (autosay) | Inquisitor | Excuse me, your majesty | Excuse me, your majesty. | before[0] | match |
| S21.02 | I_Excuses | Before (autosay) | Inquisitor | I have something to attend to | I have something to attend to. | before[1] | match |
| S21.03 | I_Excuses | Before (autosay) | King | Go ahead young lad | Go forth, old friend. | before[2] | match |
| S21.04 | I_Excuses | While walking (autosay) | King | I thought he was younger... | Huh... When did the Inquisitor become so... | walking[1] | match |
| S21.05 | I_Excuses | While walking (autosay) | King | and less... formidable | formidably bodied? | walking[2] | match |
| S22.02 | I_DoorOpen_Ch2 | Closing line (hour ends) | Inquisitor | Dance on. The b-bread line doesn't. As you... as you were. | Dance on... As you were. | body[1].closing[0] | match |
| S22.05 | I_DoorOpen_Ch2 | Talk CK05 (with [Q]) | Inquisitor | He talks about bread, then drinks it away. Nothing ever shifts. | He talks about wealth, then drinks it away. Nothing ever shifts. | body[2].talk.lines[2] | match |
| S22.06 | I_DoorOpen_Ch2 | Talk CK05 (with [Q]) | Inquisitor | I've jailed a hundred hungry people for a crown that never moves. Somebody has to... | The man from whom I stole this outfit only ever punished the meek! | body[2].talk.lines[3] | match |
| S22.07 | I_DoorOpen_Ch2 | Talk CK05 (with [Q]) | Inquisitor | Give me one reason he's worth saving. | A king that's never walked on the streets doesn't deserve to rule over them! | body[2].talk.lines[4] | match |

## Devil_Help.json

| Ref | Entry | Part | Speaker | Current | New | Where | Status |
|---|---|---|---|---|---|---|---|
| S23.01 | DH01 | Line (said once) | Devil | King died twice hint here | I do love seeing this tragedy play over and over again, but you might want to try to save the king? | lines[0] | match |
| S24.04 | DS4 | Journal note | None | the King was alone | The King got an unwanted visitor |  | not found |
| S24.05 | DS4 | Journal where | None | He retired to his chambers, and the court went dancing. | Someone broke into the King's chamber during the dance. |  | not found |
| S25.01 | CK06 | Line (said once) | Devil | Bread for bakers! A VOTE on the crown! Nobody upstairs saw that coming. | Just think how much VIOLENCE this royal revolution will inccur. Marches, war, brutalist buildings everywhere! | lines[0] | match |
| S25.02 | CK06 | Line (said once) | Devil | That's your Determinance Shift: destiny jumping its rails. Pure, glorious chaos. | And- yes, also "justice and equality" or whatever. You can have this one, libs. | lines[1] | match |
| S25.03 | CK06 | Line (said once) | Devil | A kinder world. How dreadfully satisfying. I'm gonna be sick. | A kinder world is one ripe with opportunities for me to intervene. | lines[2] | match |
| S25.04 | CK06 | Line (said once) | Devil | And if anyone upstairs asks: you never saw me. | So, who knows, if enough people likes this game despite all the obtuse dialogues and funky navigation... | lines[3] | match |
| None | None | None | Devil |  | We could do this again... Just without the saccarine, lovey-dovey ending next time. |  | not found |
| None | None | None | Devil |  | Anywhats... ROLL CREDITS. |  | not found |

## Chapter1_Overrides.json

| Ref | Entry | Part | Speaker | Current | New | Where | Status |
|---|---|---|---|---|---|---|---|
| S30.01 | C_Wine_Ch1 | Said once (autosay) | Commander | Here's the wine, Sir | Another cup of vino for the top dog. | body[0].autoOnly[0] | match |
| S34.04 | D_Caught_Ch1 | Talk CB09 (with [Q]) | Duchess | Pre-Reverend? Like a tiny little priest? | Indeed. Those are all normal words that people would say. | talk.lines[1] | match |
| S34.05 | D_Caught_Ch1 | Talk CB09 (with [Q]) | Commander | No! Like money that hasn't happened yet. | Exactly. Normal people diversify capital sources all the time. | talk.lines[2] | match |
| S34.08 | D_Caught_Ch1 | Talk CB09 (with [Q]) | Commander | ...Where am I gonna find the money? | I hate to ask this of a female, but do you have vesting money? | talk.lines[4] | match |
| S34.10 | D_Caught_Ch1 | Reply to song Story_ChurchMoney | Duchess | Commander! Where are you absconding? Is it far? | You seem excited. Did something good happen? | talk.songs[0].replies[1] | match |
| S34.11 | D_Caught_Ch1 | Reply to song Story_Forgiveness | Commander | Wait. Premium forgiveness? Recurring revenue? SO many banners. | Just my frickin' brain being genius is what happenned! | talk.songs[1].replies[0] | match |
| S34.12 | D_Caught_Ch1 | Reply to song Story_Forgiveness | Commander | Duchess, babe, hold that thought. Forever, if possible. | I'll get that old dude with the dress to VC the whole thing! | talk.songs[1].replies[1] | match |
| S34.13 | D_Caught_Ch1 | Reply to song Story_Forgiveness | Duchess | Certainly, dear. I shall nurse it like a baby. | I think it's a robe. Huh- maybe a toga? | talk.songs[1].replies[2] | match |
| S34.14 | D_Caught_Ch1 | After the talk (muttering) | Duchess | ...no money, darling... | ...weird guy...funny words... | talk.then[0] | match |
| S35.03 | D_Boast_Ch1 | Talk CB06 (with [Q]) | Duchess | Sigma! The little Greek one? How cultured. | Oh, you speak Greek? Κι εγώ! | talk.lines[1] | match |
| S35.04 | D_Boast_Ch1 | Talk CB06 (with [Q]) | Duchess | And what happened next? I'm positively nauseous with anticipation. | So, you were greeking out, and then what happened? | talk.lines[2] | match |
| S35.08 | D_Boast_Ch1 | Talk CB06 (with [Q]) | Duchess | And the capital? Has he granted you the... remuneration, dear? | So... he's giving you money for your... Greek stuff? | talk.lines[5] | match |
| S35.10 | D_Boast_Ch1 | Talk CB06 (with [Q]) | Duchess | Liquid? Oh no, did it spill? | Is that some sort of innuendo? | talk.lines[7] | match |
| S35.14 | D_Boast_Ch1 | Reply to song Story_NoMoney | Duchess | How come there's no money? But, dear, wasn't it all consummated? | Didn't you say the King was going to give you his, uhm, wet money? | talk.songs[0].replies[0] | match |
| S35.15 | D_Boast_Ch1 | Reply to song Story_Forgiveness | Commander | Wait. Premium forgiveness? Recurring revenue? SO many banners. | My frickin' brain is so genius! | talk.songs[1].replies[0] | match |
| S35.16 | D_Boast_Ch1 | Reply to song Story_Forgiveness | Commander | Duchess, babe, hold that thought. Forever, if possible. | I'll get that old dude with the dress to VC the whole thing! | talk.songs[1].replies[1] | match |
| S35.17 | D_Boast_Ch1 | Reply to song Story_Forgiveness | Duchess | Certainly, dear. I shall nurse it like a baby. | I think it's a robe. Huh- maybe a toga? | talk.songs[1].replies[2] | match |
| S35.18 | D_Boast_Ch1 | Reply to song Story_KingApproved | Commander | Fool? Ha I wanna see your project... | Bro, you're literally the court's fool. | talk.songs[2].replies[0] | match |
| S35.19 | D_Boast_Ch1 | Reply to song Story_KingApproved | Commander | But maybe I can be your angel investor?? | Come on, bro. | talk.songs[2].replies[1] | match |
| S36.03 | K_AudCo_Ch1 | Talk CB04 (with [Q]) | King | Does it come with a full cup? | Right... so my cupbearer is missing, and my cup is empty, so... | talk.lines[1] | match |
