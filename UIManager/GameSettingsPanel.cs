using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class GameSettingsPanel : MonoBehaviour
{
    public CompanyManagementPanel companyPanel;
    public DispatchPanel dispatchPanel;
    public Button dispatchButton;
    public Button expeditionMapButton;
    public AlchemyPanel alchemyPanel;
    public Button alchemyButton;
    public ForgePanel forgePanel;
    public Button forgeButton;
    public TownShopPanel shopPanel;
    public Button shopButton;
    public Button companyButton;
    public Button createCharacterButton;
    public Button abandonButton;
    public Button quitButton;
    public Button closeButton;
    public Button reportButton;
    public TMP_Text statusText;
    public GameObject quitDialog;
    public Button quitConfirmButton;
    public Button quitCancelButton;
    private float previousTimeScale;
    private bool paused;

    private void Awake()
    {
        expeditionMapButton?.onClick.AddListener(() => UIManager.Instance.OpenExpeditionMap());
        dispatchButton?.onClick.AddListener(() => { Close(); dispatchPanel.Open(); });
        shopButton?.onClick.AddListener(() => { Close(); shopPanel.Open(); });
        alchemyButton?.onClick.AddListener(() => { Close(); alchemyPanel.Open(); });
        forgeButton?.onClick.AddListener(() => { Close(); forgePanel.Open(); });
        reportButton?.onClick.AddListener(() => { Close(); UIManager.Instance.expeditionReportPanel.Open(); });
        companyButton.onClick.AddListener(() =>
        {
            if (!PlayerManager.Instance.CanManageCompany) return;
            Close();
            companyPanel.Open();
        });
        createCharacterButton.onClick.AddListener(CreateCharacter);
        abandonButton.onClick.AddListener(() => { Close(); UIManager.Instance.ShowQuestPauseMenu(); });
        closeButton.onClick.AddListener(Close);
        quitButton.onClick.AddListener(() => quitDialog.SetActive(true));
        quitCancelButton.onClick.AddListener(() => quitDialog.SetActive(false));
        quitConfirmButton.onClick.AddListener(Quit);
    }

    public void Open()
    {
        if (gameObject.activeSelf) return;
        PlayerManager player = PlayerManager.Instance;
        if (reportButton != null)
            reportButton.interactable = player.GetCurrentPlayerData()?.expeditionReport?.finished == true && player.CanManageCompany;
        companyButton.interactable = player.CanManageCompany;
        if (dispatchButton != null) dispatchButton.interactable = player.CanManageCompany;
        if (expeditionMapButton != null) expeditionMapButton.interactable = player.CanManageCompany;
        if (shopButton != null) shopButton.interactable = player.CanManageCompany;
        if (alchemyButton != null) alchemyButton.interactable = player.CanManageCompany;
        if (forgeButton != null) forgeButton.interactable = player.CanManageCompany;
        createCharacterButton.gameObject.SetActive(!player.HasLivingCharacter);
        createCharacterButton.interactable = player.CanManageCompany;
        abandonButton.gameObject.SetActive(QuestManager.Instance?.active != null ||
            MultiplayerSession.Instance?.InExpedition == true);
        statusText.text = player.CanManageCompany ? "용병단 운영과 시설 강화를 관리합니다." :
            "시설 관리와 캐릭터 생성은 원정·대기방을 나간 뒤 마을에서 가능합니다.";
        if (MultiplayerSession.Instance?.Connected == true)
            statusText.text += "\n멀티플레이는 메뉴를 열어도 계속 진행됩니다.";
        previousTimeScale = Time.timeScale;
        paused = MultiplayerSession.Instance?.Connected != true && MultiplayerSession.Instance?.InExpedition != true;
        if (paused) Time.timeScale = 0f;
        quitDialog.SetActive(false);
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(closeButton.gameObject);
        TooltipManager.Instance?.HideTooltip();
    }

    public void Close()
    {
        if (quitDialog.activeSelf)
        {
            quitDialog.SetActive(false);
            return;
        }
        gameObject.SetActive(false);
        UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(null);
    }

    private void OnDisable()
    {
        if (paused) Time.timeScale = previousTimeScale;
        paused = false;
    }

    private void CreateCharacter()
    {
        if (PlayerManager.Instance.HasLivingCharacter || !PlayerManager.Instance.CanManageCompany) return;
        LocalPlayerLogin.OpenCreationOnLoad = true;
        Close();
        SceneManager.LoadScene("Lobby");
    }

    private void Quit()
    {
        if (MultiplayerSession.Instance?.Connected == true)
            MultiplayerSession.Instance.LeaveRoom();
        PlayerManager.Instance.SavePlayerDataToPlayFab();
        quitDialog.SetActive(false);
        Close();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
