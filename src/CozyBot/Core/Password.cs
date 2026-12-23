using System;
using System.Security.Cryptography;

namespace CozyBot
{
    public static class Password
    {
        const int Rounds = 100000;

        public static string Hash(string typed)
        {
            using var derive = new Rfc2898DeriveBytes(typed, 16, Rounds, HashAlgorithmName.SHA256);
            return Convert.ToBase64String(derive.Salt) + ":" + Convert.ToBase64String(derive.GetBytes(32));
        }

        public static bool Check(string typed, string stored)
        {
            if (string.IsNullOrEmpty(typed) || string.IsNullOrEmpty(stored)) return false;
            string[] parts = stored.Split(':');
            using var derive = new Rfc2898DeriveBytes(typed, Convert.FromBase64String(parts[0]), Rounds, HashAlgorithmName.SHA256);
            byte[] wanted = Convert.FromBase64String(parts[1]), got = derive.GetBytes(32);
            int difference = 0;
            for (int i = 0; i < wanted.Length; i++) difference |= wanted[i] ^ got[i];
            return difference == 0;
        }
    }
}
