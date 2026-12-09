// Work enough to tell an image from the JIT: primes, a generic list sorted with a comparison, a dictionary and text.
using System.Collections.Generic;
using System.Text;

namespace PluginCheck.Plugin
{
    public static class Work
    {
        public static long Run(int count)
        {
            var primes = new List<int>();
            for (int n = 2; primes.Count < count; n++)
            {
                bool prime = true;
                foreach (int p in primes)
                {
                    if (p * p > n)
                        break;
                    if (n % p == 0)
                    {
                        prime = false;
                        break;
                    }
                }
                if (prime)
                    primes.Add(n);
            }
            primes.Sort((a, b) => (b % 1000).CompareTo(a % 1000) != 0 ? (b % 1000).CompareTo(a % 1000) : a.CompareTo(b));
            var lastDigits = new Dictionary<int, int>();
            foreach (int p in primes)
                lastDigits[p % 10] = lastDigits.TryGetValue(p % 10, out int seen) ? seen + 1 : 1;
            var text = new StringBuilder();
            for (int i = 0; i < 100; i++)
                text.Append(primes[i]).Append(',');
            long sum = 0;
            for (int i = 0; i < primes.Count; i++)
                sum += (long)primes[i] * (i % 7 + 1);
            return sum + lastDigits[3] * 31 + text.Length;
        }
    }
}
