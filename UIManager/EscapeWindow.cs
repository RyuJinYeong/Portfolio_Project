using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[DisallowMultipleComponent]
public class EscapeWindow : MonoBehaviour
{
    [SerializeField] private int priority;
    [SerializeField] private Button closeButton;
    [SerializeField] private UnityEvent onClose = new();
    [SerializeField] private bool blockEscape;

    private static readonly List<EscapeWindow> windows = new();
    private static long sequence;
    private static int handledFrame = -1;
    private long openedOrder;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetWindows()
    {
        windows.Clear();
        sequence = 0;
        handledFrame = -1;
    }

    private void OnEnable()
    {
        windows.Remove(this);
        windows.Add(this);
        Focus();
    }

    private void OnDisable() => windows.Remove(this);
    private void OnDestroy() => windows.Remove(this);

    public void Focus() => openedOrder = ++sequence;

    public static bool HasOpenWindow
    {
        get
        {
            windows.RemoveAll(window => window == null || !window.isActiveAndEnabled);
            return windows.Count > 0;
        }
    }

    public static bool TryCloseTop()
    {
        if (handledFrame == Time.frameCount) return true;
        windows.RemoveAll(window => window == null || !window.isActiveAndEnabled);
        EscapeWindow top = null;
        foreach (var window in windows)
        {
            if (top == null || window.priority > top.priority ||
                (window.priority == top.priority && (window.transform.IsChildOf(top.transform) ||
                 (!top.transform.IsChildOf(window.transform) && window.openedOrder > top.openedOrder))))
                top = window;
        }
        if (top == null) return false;
        handledFrame = Time.frameCount;
        if (top.blockEscape) return true;
        TooltipManager.Instance?.HideTooltip();
        InventoryItemTooltipUI.Instance?.Hide();
        if (top.closeButton != null)
        {
            if (top.closeButton.isActiveAndEnabled && top.closeButton.IsInteractable())
                top.closeButton.onClick.Invoke();
        }
        else if (top.onClose.GetPersistentEventCount() > 0)
            top.onClose.Invoke();
        else
            top.gameObject.SetActive(false);
        var selected = EventSystem.current?.currentSelectedGameObject;
        if (selected != null && !selected.activeInHierarchy)
            EventSystem.current.SetSelectedGameObject(null);
        UIManager.Instance?.ReturnToTownCameraWhenIdle();
        return true;
    }
}
