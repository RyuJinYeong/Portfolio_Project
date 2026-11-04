using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class CameraFocusRig : MonoBehaviour
{
    public static CameraFocusRig Instance { get; private set; }

    public Camera cam;               // 메인 카메라
    public float moveTime = 0.6f;
    public AnimationCurve ease = AnimationCurve.EaseInOut(0,0,1,1);

    [System.Serializable]
    public class FocusPoint { public string key; public Transform t; public float fov = 40f; }
    public List<FocusPoint> points = new();
    public List<FocusPoint> townViews = new();
    public CanvasGroup townNavigation;
    public Button previousTownViewButton, nextTownViewButton;
    public float townMoveTime = 0.4f;

    Vector3 _homePos; Quaternion _homeRot; float _homeFov;
    private int townViewIndex;
    private bool changingTownView, trackingDrag;
    private Vector2 dragStart;
    private readonly List<RaycastResult> pointerHits = new();

    public bool isFocused = false;

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        if (!cam) cam = Camera.main;
        _homePos = cam.transform.position;
        _homeRot = cam.transform.rotation;
        _homeFov = cam.fieldOfView;
        previousTownViewButton?.onClick.AddListener(() => ChangeTownView(-1));
        nextTownViewButton?.onClick.AddListener(() => ChangeTownView(1));
    }

    void OnDisable()
    {
        trackingDrag = false;
        if (townNavigation != null)
        {
            townNavigation.alpha = 0f;
            townNavigation.interactable = townNavigation.blocksRaycasts = false;
        }
        if (townViews.Count > 0 && cam != null)
        {
            StopAllCoroutines();
            cam.transform.SetPositionAndRotation(_homePos, _homeRot);
            cam.fieldOfView = _homeFov;
            changingTownView = isFocused = false;
        }
    }

    void Update()
    {
        if (townViews.Count > 0 && townNavigation != null)
        {
            bool inTown = UIManager.Instance?.TownMenuCanvas != null && UIManager.Instance.TownMenuCanvas.activeInHierarchy;
            bool available = inTown && !EscapeWindow.HasOpenWindow && !isFocused && !changingTownView;
            townNavigation.alpha = inTown && !EscapeWindow.HasOpenWindow && !isFocused ? 1f : 0f;
            townNavigation.interactable = townNavigation.blocksRaycasts = available;
            if (previousTownViewButton != null) previousTownViewButton.gameObject.SetActive(townViewIndex > 0);
            if (nextTownViewButton != null) nextTownViewButton.gameObject.SetActive(townViewIndex + 1 < townViews.Count);
            if (!available) trackingDrag = false;
            else if (Input.GetMouseButtonDown(0))
            {
                pointerHits.Clear();
                if (EventSystem.current != null)
                    EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = Input.mousePosition }, pointerHits);
                trackingDrag = !pointerHits.Exists(h => h.gameObject.GetComponentInParent<Selectable>() != null ||
                    h.gameObject.GetComponentInParent<ScrollRect>() != null);
                dragStart = Input.mousePosition;
            }
            if (trackingDrag && (Input.GetMouseButton(0) || Input.GetMouseButtonUp(0)))
            {
                Vector2 delta = (Vector2)Input.mousePosition - dragStart;
                if (Mathf.Abs(delta.x) > Mathf.Max(60f, Screen.width * 0.07f) && Mathf.Abs(delta.x) > Mathf.Abs(delta.y) * 1.2f)
                {
                    trackingDrag = false;
                    ChangeTownView(delta.x > 0 ? 1 : -1);
                }
            }
            if (Input.GetMouseButtonUp(0)) trackingDrag = false;
        }
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (UIManager.Instance != null)
                return;
            if (isFocused)
            {
                FocusHome();
                return;
            }
        }
    }

    public void ChangeTownView(int direction)
    {
        if (changingTownView || isFocused || EscapeWindow.HasOpenWindow ||
            UIManager.Instance?.TownMenuCanvas?.activeInHierarchy != true) return;
        int index = Mathf.Clamp(townViewIndex + direction, 0, townViews.Count - 1);
        if (index < 0 || index == townViewIndex || townViews[index].t == null) return;
        townViewIndex = index;
        _homePos = townViews[index].t.position;
        _homeRot = townViews[index].t.rotation;
        _homeFov = townViews[index].fov;
        TooltipManager.Instance?.HideTooltip();
        StopAllCoroutines();
        StartCoroutine(FocusHomeCo());
    }

    public void Focus(string key)
    {
        var p = points.Find(x => x.key == key);
        if (p?.t == null) return;
        StopAllCoroutines();
        changingTownView = false;
        isFocused = true;
        StartCoroutine(FocusCo(p));
    }

    public void FocusHome()
    {
        StopAllCoroutines();
        StartCoroutine(FocusHomeCo());
    }

    IEnumerator FocusCo(FocusPoint p)
    {
        var t0 = cam.transform.position; var r0 = cam.transform.rotation; var f0 = cam.fieldOfView;
        for (float t=0; t<1f; t+=Time.unscaledDeltaTime/Mathf.Max(0.01f, moveTime))
        {
            float k = ease.Evaluate(t);
            cam.transform.position = Vector3.Lerp(t0, p.t.position, k);
            cam.transform.rotation = Quaternion.Slerp(r0, p.t.rotation, k);
            cam.fieldOfView = Mathf.Lerp(f0, p.fov, k);
            yield return null;
        }
        cam.transform.position = p.t.position;
        cam.transform.rotation = p.t.rotation;
        cam.fieldOfView = p.fov;
    }

    IEnumerator FocusHomeCo()
    {
        changingTownView = true;
        var t0 = cam.transform.position; var r0 = cam.transform.rotation; var f0 = cam.fieldOfView;
        for (float t=0; t<1f; t+=Time.unscaledDeltaTime/Mathf.Max(0.01f, townViews.Count > 0 ? townMoveTime : moveTime))
        {
            float k = ease.Evaluate(t);
            cam.transform.position = Vector3.Lerp(t0, _homePos, k);
            cam.transform.rotation = Quaternion.Slerp(r0, _homeRot, k);
            cam.fieldOfView = Mathf.Lerp(f0, _homeFov, k);
            yield return null;
        }
        cam.transform.position = _homePos;
        cam.transform.rotation = _homeRot;
        cam.fieldOfView = _homeFov;

        isFocused = false;
        changingTownView = false;
    }
}
