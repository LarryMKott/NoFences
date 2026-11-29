using System;
using System.Threading.Tasks;

namespace NoFences.Util
{
    public class ThrottledExecution
    {
        private TimeSpan delay;

        private DateTime lastExecution = DateTime.Now;

        private TimeSpan TimeSinceLastExecution => DateTime.Now - lastExecution;

        private volatile bool isAwaiting;

        private Action pendingAction;

        public ThrottledExecution(TimeSpan delay)
        {
            this.delay = delay;
        }

        public async void Run(Action action)
        {
            pendingAction = action;
            if (TimeSinceLastExecution > delay)
            {
                action.Invoke();
                pendingAction = null;
            }
            else if (!isAwaiting)
            {
                isAwaiting = true;
                while (TimeSinceLastExecution < delay)
                {
                    await Task.Delay((int)(delay.TotalMilliseconds - TimeSinceLastExecution.TotalMilliseconds));
                    action.Invoke();
                }
                isAwaiting = false;
            }
            lastExecution = DateTime.Now;
        }

        /// <summary>立即执行尚未落地的最近一次回调，用于退出前冲刷。</summary>
        public void Flush()
        {
            Action action = pendingAction;
            if (action == null)
                return;
            pendingAction = null;
            isAwaiting = false;
            action.Invoke();
        }

    }
}
