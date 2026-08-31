using HexaGlide;
using TMPro;
using UnityEngine;

/// <summary>
/// Drives two indicator sprites: one turns green while the mouse button is held, the other
/// turns green just after the score moves. Both go red when idle.
///
/// The score half prefers a <see cref="GameScore"/> and listens to its Changed event, so it
/// reacts on the exact frame a merge scores rather than a frame or two later. Without one it
/// falls back to watching a label's text change, which is what it did before there was a
/// score system - so an ad scene wired the old way keeps working.
/// </summary>
public class SpriteClickColor : MonoBehaviour
{
    [Header("Mouse")]
    [SerializeField] private SpriteRenderer _mouseSprite;

    [Header("Score")]
    [SerializeField] private SpriteRenderer _scoreSprite;

    [Tooltip("The game's score. Assign this and the sprite reacts the moment a merge " +
             "scores. Leave empty to fall back to watching the label below.")]
    [SerializeField] private GameScore _score;

    [Tooltip("Fallback only, used when no GameScore is assigned: the sprite goes green " +
             "whenever this label's text changes.")]
    [SerializeField] private TMP_Text _scoreText;

    [Tooltip("How long the score sprite stays green after the last score change.")]
    [SerializeField] private float _scoreIdleDelay = 0.25f;

    [Header("Colors")]
    [SerializeField] private Color _activeColor = Color.green;
    [SerializeField] private Color _idleColor = Color.red;

    private string _lastScore;
    private float _lastScoreChangeTime;
    private bool _isMouseActive;
    private bool _isScoreActive;

    private void OnEnable()
    {
        _lastScore = _scoreText != null ? _scoreText.text : null;
        _lastScoreChangeTime = float.NegativeInfinity;

        if (_score != null) _score.Changed += OnScoreChanged;

        _isMouseActive = true;
        _isScoreActive = true;
        SetColor(_mouseSprite, false, ref _isMouseActive);
        SetColor(_scoreSprite, false, ref _isScoreActive);
    }

    private void OnDisable()
    {
        if (_score != null) _score.Changed -= OnScoreChanged;
    }

    private void Update()
    {
        SetColor(_mouseSprite, IsMousePressed(), ref _isMouseActive);
        SetColor(_scoreSprite, IsScoreChanging(), ref _isScoreActive);
    }

    private bool IsMousePressed()
    {
        return ReplayManager.GetMousePressed();
    }

    /// <summary>The score moved, so hold the sprite green for the idle delay.</summary>
    private void OnScoreChanged(int total, int gain)
    {
        _lastScoreChangeTime = Time.time;
    }

    private bool IsScoreChanging()
    {
        // With a score assigned the event has already stamped the time; polling the label
        // as well would only add a second, slower source for the same signal.
        if (_score == null && _scoreText != null && _scoreText.text != _lastScore)
        {
            _lastScore = _scoreText.text;
            _lastScoreChangeTime = Time.time;
        }

        return Time.time - _lastScoreChangeTime <= _scoreIdleDelay;
    }

    private void SetColor(SpriteRenderer sprite, bool active, ref bool isActive)
    {
        if (sprite == null || active == isActive)
            return;

        isActive = active;
        sprite.color = active ? _activeColor : _idleColor;
    }
}
