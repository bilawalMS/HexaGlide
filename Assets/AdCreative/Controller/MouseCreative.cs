using UnityEngine;

public class MouseCreative : MonoBehaviour
{
    [SerializeField] private Canvas _canvas;
    [SerializeField] private Vector3 _offset;
    [SerializeField] private Animator _animator;
    private Vector2 _pos;

    private void Update()
    {
        var pos = ReplayManager.GetMousePosition();
        RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvas.transform as RectTransform, pos + _offset, _canvas.worldCamera, out _pos);
        transform.position = _canvas.transform.TransformPoint(_pos);

        if (ReplayManager.GetMouseButtonDown())
            _animator.SetTrigger("Down");

        if (ReplayManager.GetRightMouseButtonDown())
            _animator.SetTrigger("Up");
    }
}
