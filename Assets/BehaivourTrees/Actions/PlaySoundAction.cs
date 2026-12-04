using System;
using Unity.Behavior;
using Unity.Properties;
using UnityEngine;

// Plays an FMOD event at the NPC when a Set State there would apply: under On Song or On Player when it fires, under a
// Conversation Interaction once it's heard, anywhere else as the graph builds (each cycle) if the Whens above match.
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Play Sound", story: "Play [Sound]", category: "Rules", id: "46f1943510b74f86b0dd58a7718c747a")]
public partial class PlaySoundAction : StateAction
{
    // an FMOD event path, "event:/" left out or not, e.g. SFX/Characters/Female/Queen No
    [SerializeReference] public BlackboardVariable<string> Sound;
    // On: under a Conversation Interaction, plays once the player has heard it and its Say Autos have ended.
    [SerializeReference] public BlackboardVariable<bool> WaitForInteraction = new(true);
    // On: under a Conversation Interaction, plays as it starts instead, Delay Seconds in, on the conversation's clock.
    [SerializeReference] public BlackboardVariable<bool> OnConversationStart;
    [SerializeReference] public BlackboardVariable<float> DelaySeconds;

    protected override Status OnStart()
    {
        string sound = Sound.ValueOrDefault()?.Trim();
        if (string.IsNullOrEmpty(sound))
        {
            LogFailure("Play Sound needs an FMOD event path.", isError: true);
            return Status.Failure;
        }
        if (State == null)
        {
            LogFailure("The agent has no InternalState.", isError: true);
            return Status.Failure;
        }
        sound = sound.StartsWith("event:/") ? sound : "event:/" + sound;
        if (OnConversationStart.ValueOrDefault())
        {
            ConversationInteractionModifier interaction = NodeContext.FindAbove<ConversationInteractionModifier>(this);
            if (interaction == null)
            {
                LogFailure("Play Sound: On Conversation Start needs a Conversation Interaction above it.", isError: true);
                return Status.Failure;
            }
            interaction.AddStartSound(sound, DelaySeconds.ValueOrDefault());
            return Status.Success;
        }
        SetStateAction.Register(this, State.data.characterRole, new StateEffect { sound = sound }, WaitForInteraction.ValueOrDefault(true));
        return Status.Success;
    }
}
