using NUnit.Framework;
using UnityEngine;

public class QuestDoorPassageTests
{
    [TestCase(WallOpening.Door, 0)]
    [TestCase(WallOpening.Door, 1)]
    [TestCase(WallOpening.Shoji, 0)]
    [TestCase(WallOpening.Shoji, 1)]
    [TestCase(WallOpening.ArchedDoor, 0)]
    [TestCase(WallOpening.ArchedDoor, 1)]
    public void CanWalkThroughAnOpenDoorFromEitherSide(WallOpening opening, int direction)
    {
        var plot = new GameObject("Door passage test");
        try
        {
            plot.transform.position = new Vector3(1300, 5, 1300);
            var grid = plot.AddComponent<GridSystem>();
            grid.PlaceFloor(2, 2);
            grid.PlaceFloor(2, 1);
            grid.PlaceFloor(1, 2);
            var wall = grid.PlaceWall(2, 2, direction, 0, opening);
            Assert.IsNotNull(wall);
            var walker = new GameObject("Test walker");
            walker.transform.SetParent(plot.transform, false);
            var capsule = walker.AddComponent<CharacterController>();
            capsule.height = 1.85f;
            capsule.radius = .28f;
            capsule.center = Vector3.up * capsule.height * .5f;
            capsule.skinWidth = .025f;
            capsule.stepOffset = .22f;
            capsule.minMoveDistance = 0;
            float feet = .13f - grid.wallHeight * .5f;

            void StandAt(float localZ)
            {
                capsule.enabled = false;
                walker.transform.position = wall.transform.TransformPoint(new Vector3(0f, feet, localZ));
                capsule.enabled = true;
                Physics.SyncTransforms();
            }

            void Walk(int sign)
            {
                var step = wall.transform.forward * (sign * .08f);
                for (int i = 0; i < 20; i++) capsule.Move(step);
            }

            foreach (int side in new[] { -1, 1 })
            {
                StandAt(side * .8f);
                Walk(-side);
                Assert.Greater(side * wall.transform.InverseTransformPoint(walker.transform.position).z, .15f,
                    "The closed leaf should stop the capsule.");

                Assert.IsTrue(wall.TryToggleDoor(walker.transform.position, capsule));
                grid.RebuildWallGeometry(wall);
                Assert.IsTrue(wall.IsDoorOpen, "Rebuilding a styled door must retain its pose.");
                Physics.SyncTransforms();
                Walk(-side);
                Assert.Less(side * wall.transform.InverseTransformPoint(walker.transform.position).z, -.5f,
                    "The opened doorway should admit the capsule, including over the finished floor.");

                StandAt(0f);
                Assert.IsFalse(wall.TryToggleDoor(walker.transform.position, capsule),
                    "Closing through the player should be refused.");
                StandAt(-side * .8f);
                Assert.IsTrue(wall.TryToggleDoor(walker.transform.position, capsule));
                Assert.IsFalse(wall.IsDoorOpen);
            }

            grid.ToggleOpening(2, 2, direction, opening);
            Assert.IsFalse(wall.TryToggleDoor(walker.transform.position, capsule), "A filled wall cannot be opened.");
        }
        finally
        {
            Object.DestroyImmediate(plot);
        }
    }
}
