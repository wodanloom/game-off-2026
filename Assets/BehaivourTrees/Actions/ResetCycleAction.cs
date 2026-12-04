using System;
using Unity.Behavior;
using UnityEngine;
using Action = Unity.Behavior.Action;
using Unity.Properties;

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "ResetCycle", story: "Resets Cycle [keepsDevilProgress] [keepsJournalProgress]", category: "Action", id: "9a2103fb423b803ebb50ec3ebfb7977c")]
public partial class ResetCycleAction : StateAction
{
    [SerializeReference] public BlackboardVariable<bool> KeepsDevilProgress = new(true);
    [SerializeReference] public BlackboardVariable<bool> KeepsJournalProgress = new(true);
    [SerializeReference] public BlackboardVariable<string> Chapter = new("");
    [SerializeReference] public BlackboardVariable<string> ChapterName = new("");


    protected override Status OnStart()
    {
        if (NodeContext.FindAbove<OnSongModifier>(this) == null && NodeContext.FindAbove<OnPlayerModifier>(this) == null
            && NodeContext.FindAbove<ConversationInteractionModifier>(this) == null)
        {
            LogFailure("Reset Cycle must be under an On Song, an On Player or a Conversation Interaction, or it resets as soon as the graph builds.", isError: true);
            return Status.Failure;
        }
        var effect = new StateEffect
        {
            resetsCycle = true,
            forgetsDevil = !KeepsDevilProgress.ValueOrDefault(true),
            forgetsJournal = !KeepsJournalProgress.ValueOrDefault(true),
            chapter = Chapter?.Value,
            chapterName = ChapterName?.Value,
        };
        SetStateAction.Register(this, State.data.characterRole, effect, waitForInteraction: true);
        return Status.Success;
    }

    protected override Status OnUpdate()
    {
        return Status.Success;
    }

    protected override void OnEnd()
    {
    }
}

