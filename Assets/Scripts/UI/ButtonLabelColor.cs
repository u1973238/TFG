using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Text d'un botó dels menús que canvia de color amb el fons: quan el ratolí hi passa per sobre o quan està triat amb el comandament,
// el botó es torna groc (això ja ho fa el Button) i el text es posa fosc perquè es llegeixi bé
[RequireComponent(typeof(Selectable))]
public class ButtonLabelColor : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler
{
    [SerializeField] private TextMeshProUGUI label;

    private Selectable selectable;
    private bool pointerInside;
    private bool selected;

    // Per a les proves
    public bool Highlighted { get; private set; }

    void Awake()
    {
        selectable = GetComponent<Selectable>();
        if (label == null) label = GetComponentInChildren<TextMeshProUGUI>(true);
    }

    void OnEnable()
    {
        // Com el Button: si en tornar a aparèixer encara és el botó triat, es veu triat
        pointerInside = false;
        selected = EventSystem.current != null && EventSystem.current.currentSelectedGameObject == gameObject;
        Refresh();
    }

    void OnDisable()
    {
        pointerInside = false;
        selected = false;
        Refresh();
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        pointerInside = true;
        Refresh();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        pointerInside = false;
        Refresh();
    }

    public void OnSelect(BaseEventData eventData)
    {
        selected = true;
        Refresh();
    }

    public void OnDeselect(BaseEventData eventData)
    {
        selected = false;
        Refresh();
    }

    private void Refresh()
    {
        Highlighted = (pointerInside || selected) && selectable != null && selectable.IsInteractable();
        if (label != null) label.color = Highlighted ? UIStyle.Dark : UIStyle.Text;
    }
}
