#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Cria ragdoll + hitboxes num camelo (quadrupede) a partir dos nomes dos ossos do Mesh2Motion.
/// Poe este ficheiro em Assets/Editor/.
/// Uso: abre o prefab Camel_Enemy, seleciona o objeto "Armature" e corre
///      Tools > Camel > Build Ragdoll On Selected.
/// Cada osso recebe Collider + Rigidbody + CharacterJoint (o ZombieHealth trata do resto:
/// poe os Rigidbodies em kinematic enquanto esta vivo e liga a fisica quando morre).
/// Nao ponhas Rigidbody no root do prefab.
/// </summary>
public static class CamelRagdollBuilder
{
    // ---- Ajusta aqui se os colliders ficarem finos/grossos demais ----
    // raio do collider = comprimento do segmento do osso * fator
    const float BodyRadiusFactor = 1.0f;
    const float NeckRadiusFactor = 0.7f;
    const float HeadRadiusFactor = 0.6f;
    const float LegRadiusFactor  = 0.25f;

    const float BodyMass = 10f;
    const float NeckMass = 4f;
    const float HeadMass = 4f;
    const float LegMass  = 3f;

    class Seg
    {
        public Transform bone;
        public Transform target;   // osso para onde o segmento aponta (null = esfera, usado na cabeca)
        public float radiusFactor;
        public float mass;

        public Seg(Transform bone, Transform target, float radiusFactor, float mass)
        {
            this.bone = bone;
            this.target = target;
            this.radiusFactor = radiusFactor;
            this.mass = mass;
        }
    }

    [MenuItem("Tools/Camel/Build Ragdoll On Selected")]
    static void Build()
    {
        Transform root = Selection.activeTransform;
        if (root == null)
        {
            EditorUtility.DisplayDialog("Camel Ragdoll", "Seleciona o objeto Armature do camelo (no prefab ou na cena).", "OK");
            return;
        }

        Clear(root); // repete sem duplicar

        Transform[] all = root.GetComponentsInChildren<Transform>(true);
        var map = new Dictionary<string, Transform>();
        foreach (Transform t in all)
            if (!map.ContainsKey(t.name)) map[t.name] = t;

        var segs = new List<Seg>();
        var missing = new List<string>();

        Transform Get(string n)
        {
            if (map.TryGetValue(n, out Transform t)) return t;
            missing.Add(n);
            return null;
        }

        void AddSeg(string a, string b, float radiusFactor, float mass)
        {
            Transform ta = Get(a);
            Transform tb = Get(b);
            if (ta != null && tb != null) segs.Add(new Seg(ta, tb, radiusFactor, mass));
        }

        // Corpo
        AddSeg("hips",    "spine_1", BodyRadiusFactor, BodyMass);
        AddSeg("spine_1", "spine_2", BodyRadiusFactor, BodyMass);
        AddSeg("spine_2", "spine_3", BodyRadiusFactor, BodyMass);
        AddSeg("spine_3", "spine_4", BodyRadiusFactor, BodyMass);

        // Pescoco e cabeca: procura o osso cujo nome contem "head"
        Transform spine4 = Get("spine_4");
        Transform head = null;
        foreach (Transform t in all)
        {
            string n = t.name.ToLowerInvariant();
            if (n.Contains("head") && !n.EndsWith("end")) { head = t; break; }
        }

        if (spine4 != null && head != null && head != spine4 && head.IsChildOf(spine4))
        {
            var path = new List<Transform>();
            for (Transform t = head; t != null && t != spine4; t = t.parent) path.Insert(0, t);
            path.Insert(0, spine4);

            for (int i = 0; i < path.Count - 1; i++)
                segs.Add(new Seg(path[i], path[i + 1], NeckRadiusFactor, NeckMass));

            segs.Add(new Seg(head, FarthestDescendant(head), HeadRadiusFactor, HeadMass));
        }
        else
        {
            Debug.LogWarning("[CamelRagdoll] Nao encontrei um osso 'head' por baixo de spine_4. O pescoco e a cabeca ficam sem hitbox.");
        }

        // Pernas (esquerda e direita)
        foreach (string s in new[] { "_l", "_r" })
        {
            foreach (string leg in new[] { "front_leg", "back_leg" })
            {
                AddSeg(leg + "_upper" + s, leg + "_lower" + s, LegRadiusFactor, LegMass);
                AddSeg(leg + "_lower" + s, leg + "_foot" + s,  LegRadiusFactor, LegMass);
                AddSeg(leg + "_foot" + s,  leg + "_leaf" + s,  LegRadiusFactor, LegMass);
            }
        }

        if (missing.Count > 0)
            Debug.LogWarning("[CamelRagdoll] Ossos nao encontrados (ignorados): " + string.Join(", ", missing));

        if (segs.Count == 0)
        {
            EditorUtility.DisplayDialog("Camel Ragdoll", "Nao encontrei nenhum osso conhecido por baixo do objeto selecionado.", "OK");
            return;
        }

        // 1.a passagem: collider + rigidbody em cada osso
        foreach (Seg s in segs) AddBody(s);

        // 2.a passagem: juntas, ligadas ao Rigidbody mais proximo acima na hierarquia
        foreach (Seg s in segs) AddJoint(s);

        Debug.Log("[CamelRagdoll] Criados " + segs.Count + " ossos de ragdoll." +
                  (head != null ? " Osso da cabeca: '" + head.name + "' (poe este nome em Head Name no ZombieHealth)." : ""));
    }

    [MenuItem("Tools/Camel/Remove Ragdoll From Selected")]
    static void ClearMenu()
    {
        if (Selection.activeTransform == null) return;
        Clear(Selection.activeTransform);
        Debug.Log("[CamelRagdoll] Ragdoll removido.");
    }

    static void Clear(Transform root)
    {
        foreach (Rigidbody rb in root.GetComponentsInChildren<Rigidbody>(true))
        {
            GameObject go = rb.gameObject;
            if (go == root.gameObject) continue;

            foreach (CharacterJoint j in go.GetComponents<CharacterJoint>()) Undo.DestroyObjectImmediate(j);
            foreach (Collider c in go.GetComponents<Collider>()) Undo.DestroyObjectImmediate(c);
            Undo.DestroyObjectImmediate(rb);
        }
    }

    static void AddBody(Seg s)
    {
        Transform b = s.bone;

        if (s.target != null)
        {
            // Capsula do osso ate ao osso seguinte (medida no espaco local do osso, por isso nao depende da pose)
            Vector3 v = b.InverseTransformPoint(s.target.position);
            float len = v.magnitude;
            if (len < 1e-5f) return;

            float radius = len * s.radiusFactor;
            float ax = Mathf.Abs(v.x), ay = Mathf.Abs(v.y), az = Mathf.Abs(v.z);
            int axis = 0;
            if (ay >= ax && ay >= az) axis = 1;
            else if (az >= ax && az >= ay) axis = 2;

            var cap = Undo.AddComponent<CapsuleCollider>(b.gameObject);
            cap.direction = axis;
            cap.center = v * 0.5f;
            cap.radius = radius;
            cap.height = Mathf.Max(len + radius, radius * 2f);
        }
        else
        {
            // Sem osso seguinte (cabeca): esfera
            float len = b.parent != null ? b.InverseTransformPoint(b.parent.position).magnitude : 0.2f;
            var sph = Undo.AddComponent<SphereCollider>(b.gameObject);
            sph.center = Vector3.zero;
            sph.radius = Mathf.Max(len * s.radiusFactor, 0.01f);
        }

        var rb = Undo.AddComponent<Rigidbody>(b.gameObject);
        rb.mass = s.mass;
        rb.linearDamping = 0.1f;
        rb.angularDamping = 0.3f;
    }

    static void AddJoint(Seg s)
    {
        Transform b = s.bone;
        if (b.GetComponent<Rigidbody>() == null || b.parent == null) return;

        Rigidbody parentRb = b.parent.GetComponentInParent<Rigidbody>();
        if (parentRb == null) return; // hips: o topo do ragdoll

        var j = Undo.AddComponent<CharacterJoint>(b.gameObject);
        j.connectedBody = parentRb;

        Vector3 dir = s.target != null
            ? b.InverseTransformPoint(s.target.position)
            : -b.InverseTransformPoint(b.parent.position);
        dir = dir.sqrMagnitude > 1e-8f ? dir.normalized : Vector3.right;

        Vector3 perp = Vector3.Cross(dir, Vector3.up);
        if (perp.sqrMagnitude < 0.01f) perp = Vector3.Cross(dir, Vector3.right);

        j.axis = dir;
        j.swingAxis = perp.normalized;
        j.lowTwistLimit  = new SoftJointLimit { limit = -20f };
        j.highTwistLimit = new SoftJointLimit { limit = 20f };
        j.swing1Limit    = new SoftJointLimit { limit = 35f };
        j.swing2Limit    = new SoftJointLimit { limit = 25f };
        j.enableProjection = true;
    }

    // Descendente mais afastado (em mundo) de um osso, ou null se nao tiver filhos
    static Transform FarthestDescendant(Transform t)
    {
        Transform best = null;
        float bestDist = 0f;
        foreach (Transform c in t.GetComponentsInChildren<Transform>(true))
        {
            if (c == t) continue;
            float d = (c.position - t.position).sqrMagnitude;
            if (d > bestDist) { bestDist = d; best = c; }
        }
        return best;
    }
}
#endif
