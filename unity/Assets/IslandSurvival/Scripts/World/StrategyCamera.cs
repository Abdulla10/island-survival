using System;
using UnityEngine;

namespace IslandSurvival.Client.World
{
    /// <summary>
    /// Isometric strategy camera: one-finger drag to pan, two-finger pinch to zoom, tap to select,
    /// smooth focus on a target, clamped to the island bounds, and an opening cinematic fly-in.
    /// Mouse drag / scroll wheel are supported in the editor.
    /// </summary>
    public sealed class StrategyCamera : MonoBehaviour
    {
        public Camera Cam { get; private set; }
        public event Action<Vector2> Tapped;
        public bool InputEnabled = true;

        public float MinDistance = 25f, MaxDistance = 140f;
        public Vector2 BoundsMin = new Vector2(-80, -80), BoundsMax = new Vector2(80, 80);

        private Vector3 _focus, _focusTarget;
        private float _distance = 85f, _distanceTarget = 85f;
        private const float Pitch = 52f, Yaw = 45f;

        private Vector2 _lastPan; private bool _panning; private float _downTime; private Vector2 _downPos; private bool _moved;
        private float _lastPinch;
        private float _cinematic = -1f;

        private void Awake()
        {
            Cam = GetComponent<Camera>();
            if (Cam == null) Cam = gameObject.AddComponent<Camera>();
            Cam.fieldOfView = 35f;
            Cam.nearClipPlane = 1f;
            Cam.farClipPlane = 1200f;
        }

        public void PlayIntro()
        {
            _cinematic = 0f;
            _distance = 420f;
            _focus = new Vector3(120, 0, -160);
        }

        public void FocusOn(Vector3 world, float distance = -1)
        {
            _focusTarget = new Vector3(world.x, 0, world.z);
            if (distance > 0) _distanceTarget = Mathf.Clamp(distance, MinDistance, MaxDistance);
        }

        private void Update()
        {
            if (_cinematic >= 0)
            {
                _cinematic += Time.deltaTime / 4.5f;
                float t = Mathf.SmoothStep(0, 1, Mathf.Clamp01(_cinematic));
                _focus = Vector3.Lerp(new Vector3(120, 0, -160), _focusTarget, t);
                _distance = Mathf.Lerp(420f, _distanceTarget, t);
                if (_cinematic >= 1) _cinematic = -1;
                Apply(0);
                return;
            }
            if (InputEnabled) HandleInput();
            _focus = Vector3.Lerp(_focus, _focusTarget, 1 - Mathf.Exp(-10 * Time.deltaTime));
            _distance = Mathf.Lerp(_distance, _distanceTarget, 1 - Mathf.Exp(-10 * Time.deltaTime));
            Apply(Time.deltaTime);
        }

        private void Apply(float dt)
        {
            var rot = Quaternion.Euler(Pitch, Yaw, 0);
            transform.rotation = rot;
            transform.position = _focus - rot * Vector3.forward * _distance;
        }

        private void HandleInput()
        {
            if (Input.touchCount >= 2)
            {
                var a = Input.GetTouch(0); var b = Input.GetTouch(1);
                float d = Vector2.Distance(a.position, b.position);
                if (b.phase == TouchPhase.Began || a.phase == TouchPhase.Began) _lastPinch = d;
                else
                {
                    float scale = _lastPinch / Mathf.Max(1, d);
                    _distanceTarget = Mathf.Clamp(_distanceTarget * scale, MinDistance, MaxDistance);
                    _lastPinch = d;
                }
                _panning = false; _moved = true;
                return;
            }

            bool down, held, up; Vector2 pos;
            if (Input.touchCount == 1)
            {
                var t = Input.GetTouch(0); pos = t.position;
                down = t.phase == TouchPhase.Began;
                held = t.phase == TouchPhase.Moved || t.phase == TouchPhase.Stationary;
                up = t.phase == TouchPhase.Ended;
            }
            else
            {
                pos = Input.mousePosition;
                down = Input.GetMouseButtonDown(0); held = Input.GetMouseButton(0); up = Input.GetMouseButtonUp(0);
                float wheel = Input.mouseScrollDelta.y;
                if (Mathf.Abs(wheel) > 0.01f) _distanceTarget = Mathf.Clamp(_distanceTarget * (1 - wheel * 0.1f), MinDistance, MaxDistance);
            }

            if (down) { _panning = true; _lastPan = pos; _downPos = pos; _downTime = Time.unscaledTime; _moved = false; }
            else if (held && _panning)
            {
                if (Vector2.Distance(pos, _downPos) > Screen.dpi * 0.08f) _moved = true;
                var from = GroundPoint(_lastPan); var to = GroundPoint(pos);
                if (from.HasValue && to.HasValue && _moved)
                {
                    _focusTarget += from.Value - to.Value;
                    _focus += from.Value - to.Value;
                }
                _lastPan = pos;
            }
            else if (up && _panning)
            {
                _panning = false;
                if (!_moved && Time.unscaledTime - _downTime < 0.4f) Tapped?.Invoke(pos);
            }
            _focusTarget.x = Mathf.Clamp(_focusTarget.x, BoundsMin.x, BoundsMax.x);
            _focusTarget.z = Mathf.Clamp(_focusTarget.z, BoundsMin.y, BoundsMax.y);
        }

        public Vector3? GroundPoint(Vector2 screen)
        {
            var ray = Cam.ScreenPointToRay(screen);
            var plane = new Plane(Vector3.up, new Vector3(0, 2, 0));
            return plane.Raycast(ray, out float e) ? ray.GetPoint(e) : (Vector3?)null;
        }
    }
}
