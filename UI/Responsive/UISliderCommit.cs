using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Reports a slider's value once the player has finished changing it: when the mouse or finger lets go after a
/// drag, and right away for keyboard and gamepad steps. For settings that move the menu itself while they change
/// (the UI scale resizes the window the slider is in, which would make the handle jump under the pointer).
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Slider))]
public sealed class UISliderCommit : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
{
    /// <summary>The slider's value, after a change is finished.</summary>
    public event Action<float> Committed;

    private Slider slider;
    private bool dragging;
    private bool pending;

    private void Awake()
    {
        slider = GetComponent<Slider>();
        slider.onValueChanged.AddListener(OnValueChanged);
    }

    private void OnDestroy()
    {
        if (slider != null)
            slider.onValueChanged.RemoveListener(OnValueChanged);
    }

    private void OnValueChanged(float value)
    {
        // Reported in LateUpdate: by then a press that moved the slider has also marked the drag.
        pending = true;
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        dragging = true;
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        dragging = false;
    }

    private void LateUpdate()
    {
        if (pending && !dragging)
            Commit();
    }

    private void OnDisable()
    {
        dragging = false;
        if (pending)
            Commit();
    }

    private void Commit()
    {
        pending = false;
        if (slider != null)
            Committed?.Invoke(slider.value);
    }
}
