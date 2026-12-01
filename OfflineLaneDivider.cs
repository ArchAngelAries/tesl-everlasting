using UnityEngine;

namespace OfflineEngine
{
    // The shared SixAndTwo animation draws the wide lane on the left.
    // Keep its effects, but align the divider to the client lane bounds after animation.
    public sealed class OfflineLaneDivider : MonoBehaviour
    {
        private GameBoardLane left, right;

        public void SetLanes(GameBoardLane leftLane, GameBoardLane rightLane)
        {
            left = leftLane;
            right = rightLane;
            enabled = true;
            LateUpdate();
        }

        private void LateUpdate()
        {
            if (left == null || right == null || left.BoundsDefinition == null || right.BoundsDefinition == null) return;
            float leftEdge = left.transform.position.x + left.BoundsDefinition.Definition.extents.x;
            float rightEdge = right.transform.position.x - right.BoundsDefinition.Definition.extents.x;
            Vector3 position = transform.position;
            position.x = (leftEdge + rightEdge) * 0.5f;
            transform.position = position;
        }
    }
}
