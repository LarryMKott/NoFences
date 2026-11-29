using System;
using System.Threading;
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
                ExecutePending();
            }
            else if (!isAwaiting)
            {
                isAwaiting = true;
                while (TimeSinceLastExecution < delay)
                {
                    await Task.Delay((int)(delay.TotalMilliseconds - TimeSinceLastExecution.TotalMilliseconds));
                    ExecutePending();
                }
                isAwaiting = false;
                ExecutePending();
            }
        }

        // 取走并清空 pendingAction 后执行，保证任何路径下回调至多执行一次，
        // 且执行完毕后不再残留（否则退出冲刷会把过期位置写回磁盘）
        private void ExecutePending()
        {
            Action action = Interlocked.Exchange(ref pendingAction, null);
            if (action == null)
                return;
            action.Invoke();
            lastExecution = DateTime.Now;
        }

        /// <summary>立即执行尚未落地的最近一次回调，用于退出前冲刷。</summary>
        public void Flush()
        {
            Action action = Interlocked.Exchange(ref pendingAction, null);
            if (action == null)
                return;
            isAwaiting = false;
            action.Invoke();
            lastExecution = DateTime.Now;
        }

    }
}
