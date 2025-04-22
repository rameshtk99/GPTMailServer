using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Data;

namespace GPTMailServer.Data.Repo
{
    public class LargeObjectService
    {
        private readonly MailDbContext _context;

        public LargeObjectService(MailDbContext context)
        {
            _context = context;
        }

        public async Task<uint> StoreFileAsync(byte[] fileData)
        {
            if (fileData == null) throw new ArgumentNullException(nameof(fileData));

            var connection = (NpgsqlConnection)_context.Database.GetDbConnection();
            if (connection.State != ConnectionState.Open)
            {
                await connection.OpenAsync();
            }

            await using var transaction = await connection.BeginTransactionAsync();
            try
            {
                // Create a new large object
                await using var createCmd = new NpgsqlCommand("SELECT lo_create(0)", connection, transaction);
                var oid = (uint)(await createCmd.ExecuteScalarAsync())!;

                // Open the object for writing
                await using var openCmd = new NpgsqlCommand($"SELECT lo_open({oid}, 131072)", connection, transaction);
                var fd = (int)(await openCmd.ExecuteScalarAsync())!;

                try
                {
                    // Write the data in chunks (PostgreSQL has a limit per write operation)
                    const int chunkSize = 2048; // Can be adjusted
                    for (var offset = 0; offset < fileData.Length; offset += chunkSize)
                    {
                        var chunk = Math.Min(chunkSize, fileData.Length - offset);
                        await using var writeCmd = new NpgsqlCommand("SELECT lo_put(:fd, :offset, :data)", connection, transaction);
                        writeCmd.Parameters.AddWithValue("fd", fd);
                        writeCmd.Parameters.AddWithValue("offset", offset);
                        writeCmd.Parameters.AddWithValue("data", new ArraySegment<byte>(fileData, offset, chunk));
                        await writeCmd.ExecuteNonQueryAsync();
                    }
                }
                finally
                {
                    // Close the object descriptor
                    await using var closeCmd = new NpgsqlCommand($"SELECT lo_close({fd})", connection, transaction);
                    await closeCmd.ExecuteNonQueryAsync();
                }

                await transaction.CommitAsync();
                return oid;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<byte[]> RetrieveFileAsync(uint oid)
        {
            if (oid == 0) throw new ArgumentException("Invalid OID", nameof(oid));

            var connection = (NpgsqlConnection)_context.Database.GetDbConnection();
            if (connection.State != ConnectionState.Open)
            {
                await connection.OpenAsync();
            }

            await using var transaction = await connection.BeginTransactionAsync();
            try
            {
                // Open the object for reading
                await using var openCmd = new NpgsqlCommand($"SELECT lo_open({oid}, 262144)", connection, transaction);
                var fd = (int)(await openCmd.ExecuteScalarAsync())!;

                try
                {
                    // Get the object size
                    await using var sizeCmd = new NpgsqlCommand($"SELECT lo_lseek({fd}, 0, 2)", connection, transaction);
                    var size = (int)(await sizeCmd.ExecuteScalarAsync())!;
                    await using var seekCmd = new NpgsqlCommand($"SELECT lo_lseek({fd}, 0, 0)", connection, transaction);
                    await seekCmd.ExecuteNonQueryAsync();

                    // Read the data in chunks
                    const int chunkSize = 2048; // Can be adjusted
                    var buffer = new byte[size];
                    for (var offset = 0; offset < size; offset += chunkSize)
                    {
                        var remaining = size - offset;
                        var readSize = Math.Min(chunkSize, remaining);
                        await using var readCmd = new NpgsqlCommand("SELECT lo_get(:fd, :offset, :size)", connection, transaction);
                        readCmd.Parameters.AddWithValue("fd", fd);
                        readCmd.Parameters.AddWithValue("offset", offset);
                        readCmd.Parameters.AddWithValue("size", readSize);
                        var chunk = (byte[])(await readCmd.ExecuteScalarAsync())!;
                        Array.Copy(chunk, 0, buffer, offset, chunk.Length);
                    }

                    await transaction.CommitAsync();
                    return buffer;
                }
                finally
                {
                    // Close the object descriptor
                    await using var closeCmd = new NpgsqlCommand($"SELECT lo_close({fd})", connection, transaction);
                    await closeCmd.ExecuteNonQueryAsync();
                }
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task DeleteFileAsync(uint oid)
        {
            if (oid == 0) throw new ArgumentException("Invalid OID", nameof(oid));

            var connection = (NpgsqlConnection)_context.Database.GetDbConnection();
            if (connection.State != ConnectionState.Open)
            {
                await connection.OpenAsync();
            }

            await using var transaction = await connection.BeginTransactionAsync();
            try
            {
                await using var cmd = new NpgsqlCommand($"SELECT lo_unlink({oid})", connection, transaction);
                await cmd.ExecuteNonQueryAsync();
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }
    }
}