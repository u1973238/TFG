using System.Collections.Generic;
using UnityEngine;

// L'aigua del mar: un volum invisible just per sota de la superfície. Si l'aranya hi cau, fa un esquitx i torna a
// l'últim punt segur on era a terra. Les roques que es poden empènyer (etiqueta «Pushable») tornen al seu lloc, perquè
// el trencaclosques de la placa de pressió no quedi impossible
[RequireComponent(typeof(BoxCollider))]
public class WaterVolume : MonoBehaviour
{
    [SerializeField] private Color splashColor = new Color(0.85f, 0.95f, 1f, 0.9f);

    private readonly Dictionary<Rigidbody, Pose> startPoses = new Dictionary<Rigidbody, Pose>();

    void Awake()
    {
        GetComponent<BoxCollider>().isTrigger = true;
    }

    void Start()
    {
        foreach (GameObject pushable in GameObject.FindGameObjectsWithTag("Pushable"))
        {
            Rigidbody body = pushable.GetComponent<Rigidbody>();
            if (body != null) startPoses[body] = new Pose(body.position, body.rotation);
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        Rigidbody body = other.attachedRigidbody;
        if (body == null) return;

        Vector3 surface = new Vector3(body.position.x, GetComponent<BoxCollider>().bounds.max.y + 0.5f, body.position.z);

        SpiderLocomotion spider = body.GetComponent<SpiderLocomotion>();
        if (spider != null)
        {
            Splash(surface);
            spider.Respawn();
            return;
        }

        if (startPoses.TryGetValue(body, out Pose pose))
        {
            Splash(surface);
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.position = pose.position;
            body.rotation = pose.rotation;
            body.transform.SetPositionAndRotation(pose.position, pose.rotation);
        }
    }

    private void Splash(Vector3 point)
    {
        Effects.Puff(point, Vector3.up, splashColor, 18, 0.45f, 4f);
        AudioManager.Play("splash", 0.8f);
    }
}
