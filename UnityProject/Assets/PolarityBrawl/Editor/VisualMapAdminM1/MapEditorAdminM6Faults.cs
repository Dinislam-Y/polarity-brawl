using System;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    /// <summary>
    /// Test-only fault seam. Lives only in this Editor assembly — nothing here is
    /// reachable from Player builds or runtime code. Arming is explicit and scoped
    /// to one optional operationId; Disarm is automatic is not assumed — tests must
    /// call it in teardown.
    /// </summary>
    public static class MapEditorAdminM6Faults
    {
        static WorkshopM6FaultPoint armed = WorkshopM6FaultPoint.None;
        static string armedOperation;

        /// <summary>Arm one fault point; the next matching Hit throws WorkshopM6FaultException.</summary>
        public static void Arm(WorkshopM6FaultPoint point, string operationId = null)
        {
            armed = point;
            armedOperation = operationId;
        }

        public static void Disarm()
        {
            armed = WorkshopM6FaultPoint.None;
            armedOperation = null;
        }

        public static WorkshopM6FaultPoint Armed => armed;

        /// <summary>Port implementation installed in the default pipeline.</summary>
        public sealed class Hook : IWorkshopM6Faults
        {
            public void Hit(WorkshopM6FaultPoint point, WorkshopM6Receipt receipt)
            {
                if (armed == WorkshopM6FaultPoint.None || point != armed) return;
                if (armedOperation != null && receipt?.operationId != armedOperation) return;
                armed = WorkshopM6FaultPoint.None; // a fault fires once — like a real stop
                throw new WorkshopM6FaultException(point);
            }
        }
    }
}
