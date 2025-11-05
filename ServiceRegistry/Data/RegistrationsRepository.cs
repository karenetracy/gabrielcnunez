using ServiceRegistry.DomainModels;
using System.Linq;
using System.Threading.Tasks;
using System;
using System.Diagnostics;
using System.Collections.Generic;

namespace ServiceRegistry.Data
{
    public class RegistrationsRepository : IRegistrationsRepository
    {
        private readonly IStorageClient _dataStorage;
        private const int RetryCount = 3;
        private const int SLA = 500;

        public RegistrationsRepository(IStorageClient dataStorage)
        {
            _dataStorage = dataStorage;
        }

        // Generic retry helper for Task<T> (reads)
        private async Task<T> ExecuteWithRetryAsync<T>(Func<Task<T>> action)
        {
            var stopwatch = Stopwatch.StartNew();

            for (int attempt = 1; attempt <= RetryCount; attempt++)
            {
                try
                {
                    return await action();
                }
                catch
                {
                    // If this was the last attempt or we've already exceeded SLA, rethrow
                    if (attempt == RetryCount || stopwatch.ElapsedMilliseconds >= SLA)
                        throw;

                    var remaining = SLA - stopwatch.ElapsedMilliseconds;
                    var delay = Math.Min(100, remaining); // keep per-attempt delay modest

                    if (delay > 0)
                        await Task.Delay((int)delay);
                }
            }

            // Should be unreachable
            throw new Exception("Retry failed unexpectedly.");
        }

        // Non-generic retry helper for Task (writes)
        private async Task ExecuteWithRetryAsync(Func<Task> action)
        {
            var stopwatch = Stopwatch.StartNew();

            for (int attempt = 1; attempt <= RetryCount; attempt++)
            {
                try
                {
                    await action();
                    return;
                }
                catch
                {
                    if (attempt == RetryCount || stopwatch.ElapsedMilliseconds >= SLA)
                        throw;

                    var remaining = SLA - stopwatch.ElapsedMilliseconds;
                    var delay = Math.Min(100, remaining);

                    if (delay > 0)
                        await Task.Delay((int)delay);
                }
            }

            throw new Exception("Retry failed unexpectedly.");
        }

        public async Task<Registration?> GetAsync(string serviceName)
        {
            var data = await ExecuteWithRetryAsync(() => _dataStorage.ReadDataAsync());

            return data
                .FirstOrDefault(r =>
                    string.Equals(r.ServiceName, serviceName, StringComparison.OrdinalIgnoreCase));
        }

        public async Task<Registration?> GetByVersionAsync(string serviceName, string version)
        {
            var data = await ExecuteWithRetryAsync(() => _dataStorage.ReadDataAsync());

            return data
                .Where(r =>
                    string.Equals(r.ServiceName, serviceName, StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault(r =>
                    string.Equals(r.Version, version, StringComparison.OrdinalIgnoreCase));
        }

        public async Task<Registration> CreateAsync(Registration registration)
        {
            await SaveNewItemAsync(registration);
            return registration;
        }

        private async Task SaveNewItemAsync(Registration newItem)
        {
            var readOnlyData = await ExecuteWithRetryAsync(() => _dataStorage.ReadDataAsync());

            var data = readOnlyData.ToList();
            data.Add(newItem);

            await ExecuteWithRetryAsync(() => _dataStorage.WriteDataAsync(data));
        }
    }
}