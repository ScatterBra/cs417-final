using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Samples.StarterAssets;

public partial class VRModeManager
{
    const float WalkSpeed = 1.55f;
    const float SnapAngle = 30f;
    const float BodyRadius = 0.20f;
    float fallSpeed;
    Vector3 lastWalkEntry;
    bool waitForLeftNeutral, waitForRightNeutral;

    void ConfigureQuestMotion()
    {
        origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
        // Keep XR interaction enabled. Only this manager is allowed to move the origin.
        if (locomotion != null) locomotion.SetActive(false);
        foreach (var hand in origin.GetComponentsInChildren<ControllerInputActionManager>(true))
            hand.smoothMotionEnabled = true; // no competing stick-triggered teleport ray
        if (rigCC == null) return;
        rigCC.enabled = false;
        rigCC.skinWidth = 0.025f;
        rigCC.radius = BodyRadius;
        rigCC.stepOffset = 0.32f;
        rigCC.slopeLimit = 50f;
        rigCC.minMoveDistance = 0f;
    }

    void SuppressHeldSticks()
    {
        waitForLeftNeutral = leftStick.ReadValue<Vector2>().magnitude > stickDeadzone;
        waitForRightNeutral = rightStick.ReadValue<Vector2>().magnitude > stickDeadzone;
        orbitLatched = false;
    }

    Vector2 ReadStick(Vector2 value, ref bool waitForNeutral)
    {
        float magnitude = value.magnitude;
        if (magnitude <= stickDeadzone)
        {
            waitForNeutral = false;
            return Vector2.zero;
        }
        if (waitForNeutral) return Vector2.zero;
        return (value / magnitude) * Mathf.InverseLerp(stickDeadzone, 1f, magnitude);
    }

    int ReadSnap(Vector2 stick)
    {
        // Re-arm only after returning to centre, never on repeated frames of a held stick.
        if (stick.sqrMagnitude < .09f) orbitLatched = false;
        if (orbitLatched || Mathf.Abs(stick.x) < .7f || Mathf.Abs(stick.x) <= Mathf.Abs(stick.y))
            return 0;
        orbitLatched = true;
        return stick.x > 0f ? 1 : -1;
    }

    Vector3 HeadRelative(Vector2 stick)
    {
        return Quaternion.Euler(0f, xrCam.transform.eulerAngles.y, 0f) * new Vector3(stick.x, 0f, stick.y);
    }

    public void OrbitTable(int direction)
    {
        if (tabletop && direction != 0) rig.RotateAround(pivot, Vector3.up, -Mathf.Sign(direction) * SnapAngle);
    }

    public void ZoomTable(float multiplier)
    {
        if (!tabletop || multiplier <= 0f) return;
        float newScale = Mathf.Clamp(scale * multiplier, minScale, maxScale);
        if (Mathf.Approximately(newScale, scale)) return;
        rig.position = pivot + (rig.position - pivot) * (newScale / scale);
        scale = newScale;
        SetScale(scale);
    }

    public void RecenterTable()
    {
        if (!tabletop) return;
        scale = startScale;
        Recenter();
    }

    void UpdateTabletopMotion(float dt)
    {
        var right = ReadStick(rightStick.ReadValue<Vector2>(), ref waitForRightNeutral);
        OrbitTable(ReadSnap(right));
        if (!orbitLatched && Mathf.Abs(right.y) > Mathf.Abs(right.x))
            ZoomTable(Mathf.Exp(-right.y * zoomRate * dt));

        var left = ReadStick(leftStick.ReadValue<Vector2>(), ref waitForLeftNeutral);
        Vector3 next = pivot + HeadRelative(left) * (panSpeed * scale * dt);
        if (grid != null)
        {
            Vector3 local = grid.transform.InverseTransformPoint(next);
            local.x = Mathf.Clamp(local.x, 0f, grid.width * grid.cellSize);
            local.z = Mathf.Clamp(local.z, 0f, grid.height * grid.cellSize);
            next = grid.transform.TransformPoint(local);
        }
        rig.position += next - pivot;
        pivot = next;
    }

    void UpdateWalkCapsule()
    {
        Vector3 head = rig.InverseTransformPoint(xrCam.transform.position);
        float height = Mathf.Clamp(head.y + .08f, .65f, 2.4f);
        if (Mathf.Abs(rigCC.height - height) > .005f) rigCC.height = height;
        var center = new Vector3(head.x, rigCC.height * .5f + rigCC.skinWidth, head.z);
        if ((rigCC.center - center).sqrMagnitude > .000025f) rigCC.center = center;
    }

    void UpdateWalkMotion(float dt)
    {
        if (rigCC == null || !rigCC.enabled) return;
        var right = ReadStick(rightStick.ReadValue<Vector2>(), ref waitForRightNeutral);
        int snap = ReadSnap(right);
        if (snap != 0) rig.RotateAround(xrCam.transform.position, Vector3.up, snap * SnapAngle);
        UpdateWalkCapsule();
        var left = ReadStick(leftStick.ReadValue<Vector2>(), ref waitForLeftNeutral);
        if (rigCC.isGrounded && fallSpeed < 0f) fallSpeed = -1f;
        fallSpeed = Mathf.Max(-12f, fallSpeed + Physics.gravity.y * dt);
        var flags = rigCC.Move((HeadRelative(left) * WalkSpeed + Vector3.up * fallSpeed) * dt);
        if ((flags & CollisionFlags.Below) != 0) fallSpeed = -1f;
        // The grass has a finite collider. Recover if a player walks past its edge.
        if (grid != null && rig.position.y < grid.transform.position.y - 1f)
            BeginWalk(lastWalkEntry);
    }

    // Floor cells may contain furniture, especially at the centre of a furnished room.
    internal bool TryFindWalkEntry(Vector3 preferred, int level, out Vector3 entry)
    {
        entry = preferred;
        if (grid == null) return true;
        Physics.SyncTransforms();
        bool CanStand(Vector3 cell, out Vector3 feet)
        {
            feet = cell;
            if (!grid.TryGetCellAt(cell, out int x, out int z)) return false;
            bool tile = grid.HasFloor(x, z, level);
            if (level > 0 && !tile) return false;
            if (tile) feet.y = grid.FloorCenterWorld(x, z, level).y + grid.FloorScale().y * .5f;
            feet.y += .025f;
            float height = Mathf.Clamp(rig.InverseTransformPoint(xrCam.transform.position).y + .08f, .65f, 2.4f);
            return !Physics.CheckCapsule(feet + Vector3.up * (BodyRadius + .02f),
                feet + Vector3.up * (height - BodyRadius), BodyRadius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        }
        if (CanStand(preferred, out entry)) return true;
        float best = float.PositiveInfinity;
        for (int x = 0; x < grid.width; x++)
        for (int z = 0; z < grid.height; z++)
        {
            Vector3 cell = grid.FloorCenterWorld(x, z, level);
            cell.y = grid.transform.position.y + grid.LevelBaseY(level);
            float distance = (cell - preferred).sqrMagnitude;
            if (distance >= best || !CanStand(cell, out var feet)) continue;
            entry = feet;
            best = distance;
        }
        return !float.IsPositiveInfinity(best);
    }
}
