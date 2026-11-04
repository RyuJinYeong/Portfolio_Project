using UnityEngine;
using UnityEngine.UI;

public class CraftingWindowUI : MonoBehaviour
{
    public ForgePanel forge;
    public AlchemyPanel alchemy;
    public Button forgeTab, alchemyTab, closeButton;
    public GameObject forgeTabSelection, alchemyTabSelection;

    private void Awake()
    {
        forgeTab.onClick.AddListener(forge.Open);
        alchemyTab.onClick.AddListener(alchemy.Open);
        closeButton.onClick.AddListener(Close);
    }

    public void Show(bool showAlchemy)
    {
        gameObject.SetActive(true);
        forge.gameObject.SetActive(!showAlchemy);
        alchemy.gameObject.SetActive(showAlchemy);
        forgeTab.interactable = showAlchemy;
        alchemyTab.interactable = !showAlchemy;
        if (forgeTabSelection != null) forgeTabSelection.SetActive(!showAlchemy);
        if (alchemyTabSelection != null) alchemyTabSelection.SetActive(showAlchemy);
        transform.SetAsLastSibling();
    }

    public void Close()
    {
        gameObject.SetActive(false);
        UIManager.Instance?.ReturnFromFacility();
    }
}
