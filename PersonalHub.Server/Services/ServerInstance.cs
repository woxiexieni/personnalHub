using System;

namespace personalHub.Server.Services
{
    /// <summary>
    /// 服务端实例身份（R22 双机防串库）。
    ///
    /// 为什么需要：两台电脑各跑一个服务端（出租屋 / 公司），库是两个独立副本。
    /// 客户端只认地址不认库，换了服务器还以为连着原来那个，Synced 水位把差异全掩盖了 ——
    /// 表现就是"手机换服务器同步后，目标表格只剩一条"（R22）。
    ///
    /// 这里给每个服务端实例发一个身份证：首次启动生成 GUID 存进 server-instance.txt，
    /// 之后每次 Ping 都带出去。客户端发现身份变了 = 换库了 = 触发全量对账重传。
    ///
    /// 存文件不存数据库是刻意的：拷 db3 救火（把家里的库覆盖到公司）时，
    /// 身份证不会跟着库走，公司实例仍是自己的 GUID —— 客户端会把它当"新库"
    /// 做一次全量重传，服务端按 id upsert 幂等，无副作用。
    /// </summary>
    public static class ServerInstance
    {
        private static readonly Lazy<string> _id = new(LoadOrCreate);

        /// <summary>本服务端实例的身份。首次访问生成并持久化，之后稳定不变。</summary>
        public static string Id => _id.Value;

        private static string LoadOrCreate()
        {
            try
            {
                string path = Path.Combine(AppContext.BaseDirectory, "server-instance.txt");

                if (File.Exists(path))
                {
                    string existing = File.ReadAllText(path).Trim();
                    if (existing.Length > 0) return existing;
                }

                string fresh = Guid.NewGuid().ToString("N");
                File.WriteAllText(path, fresh);
                return fresh;
            }
            catch
            {
                // 文件系统不可写（极端环境）：退化为进程内临时身份。
                // 代价只是客户端把每次服务端重启都当"换库"多做一轮全量重传，幂等无害。
                return Guid.NewGuid().ToString("N");
            }
        }
    }
}
