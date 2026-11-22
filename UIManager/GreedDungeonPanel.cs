using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class GreedDungeonPanel : MonoBehaviour
{
    public TMP_Text titleText;
    public TMP_Text remainingText;
    public Button[] choiceButtons;
    public TMP_Text[] choiceTitles;
    public TMP_Text[] choiceDescriptions;
    public Button actionButton;
    public TMP_Text actionText;
    public Transform[] choiceVoters;
    public Image[] choiceFlags;
    public Sprite[] strengthFlags;

    private void Awake()
    {
        for (int i = 0; i < choiceButtons.Length; i++)
        {
            int index = i;
            choiceButtons[i].onClick.AddListener(() => Choose(index));
        }
        actionButton.onClick.AddListener(Act);
    }

    public void OpenShared(MultiplayerSession.ExpeditionState state)
    {
        var decision = state.decision;
        var runtime = state.runtime;
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        titleText.text = "더 깊은 곳으로";
        remainingText.text = GreedDungeon.Summary(runtime) +
            (runtime.greed.floor < GreedDungeon.FloorCount
                ? $"\n선택 효과는 다음 층부터 귀환까지 적용 · 다음 층 실패 시 장비별 소실 확률 {GreedDungeon.LossChance(runtime.greed.floor + 1)}%" : "") +
            "\n한 명이라도 귀환을 선택하면 함께 귀환합니다.\n" + state.text;
        for (int i = 0; i < choiceButtons.Length; i++)
        {
            bool visible = runtime.greed.floor < GreedDungeon.FloorCount && i < runtime.greed.choices.Count;
            choiceButtons[i].gameObject.SetActive(visible);
            choiceVoters[i].gameObject.SetActive(visible);
            choiceButtons[i].interactable = !decision.rolling && decision.winner == null;
            if (!visible) continue;
            choiceTitles[i].text = GreedDungeon.ChoiceTitle(runtime.greed.choices[i]);
            choiceFlags[i].sprite = strengthFlags[Mathf.Clamp(runtime.greed.choices[i].strength, 1, 3) - 1];
            choiceDescriptions[i].text = GreedDungeon.ChoiceText(runtime, runtime.greed.choices[i]);
        }
        actionText.text = "전리품을 가지고 귀환";
        actionButton.interactable = decision.winner == null;
    }

    public void Open()
    {
        var runtime = QuestManager.Instance?.active;
        if (runtime?.greed == null || MultiplayerSession.Instance?.InExpedition == true) return;
        if (!runtime.greed.settled && QuestManager.Instance.GetCurrentRouteNode()?.type == QuestRouteNodeType.GreedChest)
        {
            gameObject.SetActive(false);
            UIManager.Instance.OpenQuestEncounter();
            return;
        }
        UIManager.Instance.questNodeMapPanel?.Close();
        gameObject.SetActive(true);
        foreach (var voters in choiceVoters) voters.gameObject.SetActive(false);
        actionButton.interactable = true;
        transform.SetAsLastSibling();
        var node = QuestManager.Instance.GetCurrentRouteNode();
        bool gate = node?.type == QuestRouteNodeType.GreedGate && !runtime.greed.settled;
        if (gate) GreedDungeon.EnsureChoices(runtime);
        bool saved = PlayerManager.Instance.SaveGreedProgress();
        titleText.text = runtime.greed.settled ? "탐욕던전 귀환" : gate ? "더 깊은 곳으로" :
            node?.type == QuestRouteNodeType.GreedChest ? "탐욕의 보물상자" : "전투 전리품";
        remainingText.text = GreedDungeon.Summary(runtime) +
            (gate && runtime.greed.floor < GreedDungeon.FloorCount
                ? $"\n선택 효과는 다음 층부터 귀환까지 적용 · 다음 층 실패 시 장비별 소실 확률 {GreedDungeon.LossChance(runtime.greed.floor + 1)}%" : "") +
            (saved ? "" : "\n저장 실패 · 버튼을 눌러 다시 시도하세요.");
        for (int i = 0; i < choiceButtons.Length; i++)
        {
            bool visible = gate && runtime.greed.floor < GreedDungeon.FloorCount && i < runtime.greed.choices.Count;
            choiceButtons[i].gameObject.SetActive(visible);
            choiceButtons[i].interactable = true;
            if (!visible) continue;
            choiceTitles[i].text = GreedDungeon.ChoiceTitle(runtime.greed.choices[i]);
            choiceFlags[i].sprite = strengthFlags[Mathf.Clamp(runtime.greed.choices[i].strength, 1, 3) - 1];
            choiceDescriptions[i].text = GreedDungeon.ChoiceText(runtime, runtime.greed.choices[i]);
        }
        actionText.text = runtime.greed.settled || gate ? "전리품을 가지고 귀환" :
            runtime.greed.pendingLoot.Count > 0 ? "전리품 확인" : "상자 열기";
    }

    private void Choose(int index)
    {
        if (MultiplayerSession.Instance?.InExpedition == true)
        {
            MultiplayerSession.Instance.ChooseExpeditionOption(index.ToString());
            return;
        }
        var runtime = QuestManager.Instance?.active;
        if (runtime?.greed == null) return;
        var before = GreedDungeon.Copy(runtime);
        if (!GreedDungeon.Descend(runtime, index)) return;
        if (!PlayerManager.Instance.SaveGreedProgress())
        {
            QuestManager.Instance.active = before;
            Open();
            return;
        }
        gameObject.SetActive(false);
        UIManager.Instance.OpenQuestNodeMap();
    }

    internal void Act()
    {
        if (MultiplayerSession.Instance?.InExpedition == true)
        {
            MultiplayerSession.Instance.ChooseExpeditionOption("return");
            return;
        }
        var runtime = QuestManager.Instance?.active;
        if (runtime?.greed == null) return;
        if (runtime.greed.settled) { GreedDungeon.FinishSolo(runtime.greed.failed); return; }
        var node = QuestManager.Instance.GetCurrentRouteNode();
        if (node?.type == QuestRouteNodeType.GreedGate) { GreedDungeon.FinishSolo(false); return; }
        if (node == null) return;
        if (node.type == QuestRouteNodeType.GreedChest && !node.cleared) GreedDungeon.PrepareChest(runtime);
        if (!PlayerManager.Instance.SaveGreedProgress()) { Open(); return; }
        if (runtime.greed.pendingLoot.Count == 0)
        {
            QuestManager.Instance.CompleteCurrentRouteNode();
            if (!PlayerManager.Instance.SaveGreedProgress()) { Open(); return; }
            gameObject.SetActive(false);
            UIManager.Instance.OpenQuestNodeMap();
            return;
        }
        foreach (var slot in runtime.greed.pendingLoot)
        {
            var equipment = runtime.greed.lootEquipment.Find(e => e.instanceId == slot.equipmentInstanceId);
            if (equipment != null) EquipmentInstanceRepository.AddRuntime(equipment);
        }
        if (UIManager.Instance.OpenBattleLoot(runtime.greed.pendingLoot, () =>
        {
            runtime.greed.pendingLoot.Clear();
            UIManager.Instance.OpenQuestNodeMap();
        }))
        {
            gameObject.SetActive(false);
            if (node.type == QuestRouteNodeType.GreedChest)
            {
                UIManager.Instance.questNodeMapPanel.Close();
                UIManager.Instance.SetExpeditionButtonState(false, false);
                StageManager.Instance?.ActivateEncounterPresentation(QuestManager.Instance.GetOrAssignCurrentEncounter());
            }
        }
    }
}
