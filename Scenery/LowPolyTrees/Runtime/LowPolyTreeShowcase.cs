using UnityEngine;

/// <summary>
/// A camera for looking round low poly trees (the tree tools' Create Showcase Scene puts one on the scene's camera):
/// hold the right mouse button and move the mouse to look, WASD or the arrow keys to move, Q and E to go down and up,
/// Shift to go faster. Click a tree to probe its collider: a marker lands where the ray hit it, with the tree's name,
/// the part that was hit (wood or leaves) and the triangle. Works with either input backend.
/// </summary>
[RequireComponent(typeof(Camera))]
[AddComponentMenu("Low Poly Trees/Low Poly Tree Showcase")]
public sealed class LowPolyTreeShowcase : MonoBehaviour
{
    [SerializeField, Tooltip("Metres per second.")]
    private float moveSpeed = 10f;
    [SerializeField, Tooltip("Speed multiplier while Shift is held.")]
    private float fastMultiplier = 3f;
    [SerializeField, Tooltip("Degrees turned per pixel the mouse moves while the right button is held.")]
    private float lookSpeed = 0.2f;
    [SerializeField, Tooltip("How far a click probes, in metres.")]
    private float probeDistance = 500f;
    [SerializeField, Tooltip("The colour of the marker left where a click hit.")]
    private Color markerColour = new Color(1f, 0.15f, 0.1f);

    private Camera view;
    private float yaw, pitch;
    private Vector2 lastMouse;
    private Transform marker;
    private string probe = "Click a tree to probe its collider.";

    private enum Control { Forward, Back, Left, Right, Down, Up, Fast, Look }

    private void Awake()
    {
        view = GetComponent<Camera>();
        Vector3 angles = transform.eulerAngles;
        yaw = angles.y;
        pitch = angles.x > 180f ? angles.x - 360f : angles.x;
        lastMouse = MousePosition();
    }

    private void Update()
    {
        Vector2 mouse = MousePosition();
        Vector2 delta = mouse - lastMouse;
        lastMouse = mouse;
        if (Held(Control.Look))
        {
            yaw += delta.x * lookSpeed;
            pitch = Mathf.Clamp(pitch - delta.y * lookSpeed, -89f, 89f);
            transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
        }

        Vector3 move = Vector3.zero;
        if (Held(Control.Forward)) move += transform.forward;
        if (Held(Control.Back)) move -= transform.forward;
        if (Held(Control.Right)) move += transform.right;
        if (Held(Control.Left)) move -= transform.right;
        if (Held(Control.Up)) move += Vector3.up;
        if (Held(Control.Down)) move -= Vector3.up;
        if (move != Vector3.zero)
            transform.position += move.normalized * (moveSpeed * (Held(Control.Fast) ? fastMultiplier : 1f) * Time.deltaTime);

        if (Clicked())
            Probe(mouse);
    }

    /// <summary>Casts a physics ray through a point of the screen and reports what it hit.</summary>
    private void Probe(Vector2 screenPoint)
    {
        Ray ray = view.ScreenPointToRay(screenPoint);
        if (!Physics.Raycast(ray, out RaycastHit hit, probeDistance))
        {
            probe = "Nothing there.";
            if (marker != null)
                marker.gameObject.SetActive(false);
            return;
        }
        if (LowPolyTree.TryGetPart(hit, out LowPolyTree tree, out TreePart part))
            probe = string.Format("{0}: {1} (its {1} collider, triangle {2}), {3:0.0} m away", tree.name, part == TreePart.Wood ? "wood" : "leaves",
                hit.triangleIndex, hit.distance);
        else
            probe = string.Format("{0}, {1:0.0} m away", hit.collider.name, hit.distance);
        ShowMarker(hit.point, hit.distance);
    }

    private void ShowMarker(Vector3 point, float distance)
    {
        if (marker == null)
        {
            GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = "Probe Marker";
            Destroy(sphere.GetComponent<Collider>());
            Renderer renderer = sphere.GetComponent<Renderer>();
            renderer.material.color = markerColour;
            marker = sphere.transform;
        }
        marker.gameObject.SetActive(true);
        marker.position = point;
        marker.localScale = Vector3.one * Mathf.Max(0.06f, distance * 0.012f);
    }

    private void OnGUI()
    {
        const float width = 470f;
        GUI.Box(new Rect(10f, 10f, width, 62f), GUIContent.none);
        GUI.Label(new Rect(18f, 14f, width - 16f, 22f), "Right mouse: look   WASD: move   Q / E: down / up   Shift: faster   Click: probe");
        GUI.Label(new Rect(18f, 38f, width - 16f, 30f), probe);
    }

    // ------------------------------------------------------------------ input (either backend)

    private static bool Held(Control control)
    {
#if ENABLE_INPUT_SYSTEM
        UnityEngine.InputSystem.Keyboard keyboard = UnityEngine.InputSystem.Keyboard.current;
        UnityEngine.InputSystem.Mouse mouse = UnityEngine.InputSystem.Mouse.current;
        if (control == Control.Look)
            return mouse != null && mouse.rightButton.isPressed;
        if (keyboard == null)
            return false;
        switch (control)
        {
            case Control.Forward: return keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed;
            case Control.Back: return keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed;
            case Control.Left: return keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed;
            case Control.Right: return keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed;
            case Control.Down: return keyboard.qKey.isPressed;
            case Control.Up: return keyboard.eKey.isPressed;
            case Control.Fast: return keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
            default: return false;
        }
#elif ENABLE_LEGACY_INPUT_MANAGER
        switch (control)
        {
            case Control.Look: return Input.GetMouseButton(1);
            case Control.Forward: return Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow);
            case Control.Back: return Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow);
            case Control.Left: return Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow);
            case Control.Right: return Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow);
            case Control.Down: return Input.GetKey(KeyCode.Q);
            case Control.Up: return Input.GetKey(KeyCode.E);
            case Control.Fast: return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            default: return false;
        }
#else
        return false;
#endif
    }

    private static bool Clicked()
    {
#if ENABLE_INPUT_SYSTEM
        UnityEngine.InputSystem.Mouse mouse = UnityEngine.InputSystem.Mouse.current;
        return mouse != null && mouse.leftButton.wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetMouseButtonDown(0);
#else
        return false;
#endif
    }

    private static Vector2 MousePosition()
    {
#if ENABLE_INPUT_SYSTEM
        UnityEngine.InputSystem.Mouse mouse = UnityEngine.InputSystem.Mouse.current;
        return mouse != null ? mouse.position.ReadValue() : Vector2.zero;
#elif ENABLE_LEGACY_INPUT_MANAGER
        Vector3 position = Input.mousePosition;
        return new Vector2(position.x, position.y);
#else
        return Vector2.zero;
#endif
    }
}
