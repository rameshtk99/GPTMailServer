using System.Data;
using System.Text;
using GPTMailServer.Models.ViewModel;
using GPTMailServer.Services;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using static GPTMailServer.Models.Helper;
using static GPTMailServer.Models.MailDbModel;
using static GPTMailServer.Models.ViewModel.AccountViewModel;

namespace GPTMailServer.Data.Repo
{
    public class AccountDB
    {
        private readonly MailDbContext _context;
        private readonly Encryption _encryption;
        public AccountDB(MailDbContext context, Encryption encryption)
        {
            _context = context;
            _encryption = encryption;
        }
        
        public async Task<bool> IsEmailRegistered(string email)
        {
            return await _context.MailUsers
                .AnyAsync(u => u.emailaddress == email && !u.isdelete);
        }


        public async Task<DataResult> CreateMailUser(MailUser newUser)
        {
            var result = new DataResult();
            await using var transaction = await _context.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted
            );

            try
            {
                // Double-check email existence within transaction
                bool emailExists = await _context.MailUsers
                    .AsNoTracking() // Better performance for existence check
                    .AnyAsync(u => u.emailaddress == newUser.emailaddress && !u.isdelete);

                if (emailExists)
                {
                    await transaction.RollbackAsync();
                    result.IsSuccess = false;
                    result.Message = $"Email already registered: {newUser.emailaddress}";
                    return result;
                }

                // Add and save
                await _context.MailUsers.AddAsync(newUser);
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                result.IsSuccess = true;
                result.Message = $"User created successfully. ID: {newUser.mailuserid}";
                
            }
            catch (DbUpdateException dbEx) when (dbEx.InnerException is PostgresException pgEx &&
                                                pgEx.SqlState == "40001") // Serialization failure
            {
                await transaction.RollbackAsync();
                result.IsSuccess = false;
                result.Message = "Concurrency conflict: Please retry your request";
            }
            catch (DbUpdateException dbEx)
            {
                await transaction.RollbackAsync();
                // Get the deepest inner exception
                Exception innerEx = dbEx;
                while (innerEx.InnerException != null) innerEx = innerEx.InnerException;
                result.IsSuccess = false;
                result.Message = $"Database error: {innerEx.Message}";
                // Log the full stack trace for debugging
                Console.WriteLine($"Full error: {dbEx.ToString()}");
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                result.IsSuccess = false;
                result.Message = $"Unexpected error: {ex.Message}";
            }

            return result;
        }
        public async Task<DataResult<dynamic>> GetMailUser(string email, string password)
        {
            var result = new DataResult<dynamic>(); // Using dynamic

            try
            {
                var user = await _context.MailUsers
                    .AsNoTracking()
                    .FirstOrDefaultAsync(u => u.emailaddress == email && !u.isdelete && u.isactive);

                if (user == null)
                {
                    result.IsSuccess = false;
                    result.Message = "Invalid email or password";
                    return result;
                }

                var hashedInputPassword = _encryption.HashPassword(password, user.salt);

                if (hashedInputPassword != user.passwordhash)
                {
                    result.IsSuccess = false;
                    result.Message = "Invalid email or password";
                    return result;
                }

                result.IsSuccess = true;
                result.Message = "Login successful";

                // Create dynamic object with only the needed properties
                result.Data = new List<dynamic>
                {
                    new
                    {
                        //MailUserId = user.mailuserid,
                        //EmailAddress = user.emailaddress,
                        FullName = user.fullname
                    }
                };
            }
            catch (Exception ex)
            {
                result.IsSuccess = false;
                result.Message = $"Login error: {ex.Message}";
                Console.WriteLine($"Login error for {email}: {ex}");
            }

            return result;
        }
        
        public async Task<UserData> GetUserData(string email)
        {
            new UserData
            {
                MailUserId = null,
                EmailAddress = null
            };
            try 
            {
                var user = await _context.MailUsers
                    .AsNoTracking()
                    .FirstOrDefaultAsync(u => u.emailaddress == email);

                if (user == null)
                {
                    return new UserData
                    {
                        MailUserId = null,
                        EmailAddress = null
                    };
                }

                return new UserData
                {
                    MailUserId = user?.mailuserid,
                    EmailAddress = user?.emailaddress
                };
            }
            catch (Exception )
            {
                return new UserData
                {
                    MailUserId = null,
                    EmailAddress = null
                };
            }
        }

        public async Task<List<InboxViewModel>> GetInbox(long mailUserId)
        {
            try
            {
                var inboxItems = await _context.Inboxes
                    .Where(x => x.mailuserid == mailUserId && x.isdeleted == false && x.istrash == false)
                    .OrderByDescending(x => x.receivedat)
                    .Select(x => new InboxViewModel
                    {
                        MessageId = x.messageid,
                        SenderEmail = x.senderemail,
                        SenderName = x.sendername,
                        Subject = x.subject,
                        BodySnippet = x.body != null ?
                            x.body.Length > 0 ?
                                x.body.Substring(0, Math.Min(100, x.body.Length)) :
                            null :
                        null,
                        ReceivedAt = x.receivedat,
                        Headers = x.headers,
                        IsRead = x.isread,
                        IsStarred = x.isstarred,
                        HasAttachments = x.hasattachments
                    })
                    .ToListAsync();

                return inboxItems;
            }
            catch (Exception ex)
            {
                // Log the exception if you have logging configured
                throw new Exception($"Error retrieving inbox: {ex.Message}");
            }
        }
        public async Task<List<InboxViewModel>> GetTrashbox(long mailUserId)
        {
            try
            {
                var inboxItems = await _context.Inboxes
                    .Where(x => x.mailuserid == mailUserId && x.isdeleted == false && x.istrash == true)
                    .OrderByDescending(x => x.receivedat)
                    .Select(x => new InboxViewModel
                    {
                        MessageId = x.messageid,
                        SenderEmail = x.senderemail,
                        SenderName = x.sendername,
                        Subject = x.subject,
                        BodySnippet = x.body != null ?
                            x.body.Length > 0 ?
                                x.body.Substring(0, Math.Min(100, x.body.Length)) :
                            null :
                        null,
                        ReceivedAt = x.receivedat,
                        Headers = x.headers,
                        IsRead = x.isread,
                        IsStarred = x.isstarred,
                        HasAttachments = x.hasattachments
                    })
                    .ToListAsync();

                return inboxItems;
            }
            catch (Exception ex)
            {
                // Log the exception if you have logging configured
                throw new Exception($"Error retrieving inbox: {ex.Message}");
            }
        }
        public async Task<List<InboxViewModel>> GetStarredBox(long mailUserId)
        {
            try
            {
                var inboxItems = await _context.Inboxes
                    .Where(x => x.mailuserid == mailUserId && x.isdeleted == false && x.istrash == false && x.isstarred == true)
                    .OrderByDescending(x => x.receivedat)
                    .Select(x => new InboxViewModel
                    {
                        MessageId = x.messageid,
                        SenderEmail = x.senderemail,
                        SenderName = x.sendername,
                        Subject = x.subject,
                        BodySnippet = x.body != null ?
                            x.body.Length > 0 ?
                                x.body.Substring(0, Math.Min(100, x.body.Length)) :
                            null :
                        null,
                        ReceivedAt = x.receivedat,
                        Headers = x.headers,
                        IsRead = x.isread,
                        IsStarred = x.isstarred,
                        HasAttachments = x.hasattachments
                    })
                    .ToListAsync();

                return inboxItems;
            }
            catch (Exception ex)
            {
                // Log the exception if you have logging configured
                throw new Exception($"Error retrieving inbox: {ex.Message}");
            }
        }

        public async Task<InboxViewModel> GetEmailDetail(string MessageId, long userId)
        {
            try
            {
                var email = await _context.Inboxes
                    .Where(x => x.messageid == MessageId && x.mailuserid == userId)
                    .FirstOrDefaultAsync();

                if (email == null)
                {
                    throw new KeyNotFoundException($"Email with ID {MessageId} not found");
                }

                // Update read status if not already read
                if (!email.isread)
                {
                    email.isread = true;
                    await _context.SaveChangesAsync();
                }

                return new InboxViewModel
                {
                    MessageId = email.messageid,
                    SenderEmail = email.senderemail,
                    SenderName = email.sendername,
                    Subject = email.subject,
                    BodySnippet = email.body,
                    ReceivedAt = email.receivedat,
                    Headers = email.headers,
                    IsRead = email.isread,
                    IsStarred = email.isstarred,
                    HasAttachments = email.hasattachments,
                    Attachments = email.attachments.Select(a => new AccountViewModel.InboxViewModel.AttachmentViewModel
                    {
                        FileName = a.filename,
                        FileSize = a.filesize,
                        ContentType = a.contenttype,
                        FilePath = null // Assuming file path is not available in the current context
                    }).ToList()
                };

            }
            catch (Exception ex) when (ex is not KeyNotFoundException)
            {
                // Log the exception if you have logging configured
                throw new Exception($"Error retrieving email detail: {ex.Message}");
            }
        }
        public async Task<bool> MarkEmailAsRead(long inboxId)
        {
            try
            {
                var email = await _context.Inboxes.FindAsync(inboxId);
                if (email == null) return false;
                email.isread = true;
                await _context.SaveChangesAsync();
                return true;
            }
            catch (Exception ex)
            {
                // Log the exception if you have logging configured
                throw new Exception($"Error marking email as read: {ex.Message}");
            }
        }

        public async Task<bool> TrashEmail(string MessageId) 
        {
            try
            {
                var email = await _context.Inboxes.FirstOrDefaultAsync
                                           (x => x.messageid == MessageId && x.istrash == false);
                if (email == null) return false;
                email.istrash = true; // Toggle starred status
                await _context.SaveChangesAsync();
                return true;
            }
            catch (Exception ex)
            {
                // Log the exception if you have logging configured
                throw new Exception($"Error marking email as read: {ex.Message}");
            }
        }
        public async Task<bool> MovetoInbox(string MessageId)
        {
            try
            {
                var email = await _context.Inboxes.FirstOrDefaultAsync
                                           (x => x.messageid == MessageId && x.istrash == true);
                if (email == null) return false;
                email.istrash = false; // Toggle starred status
                await _context.SaveChangesAsync();
                return true;
            }
            catch (Exception ex)
            {
                // Log the exception if you have logging configured
                throw new Exception($"Error marking email as read: {ex.Message}");
            }
        }

        public async Task<unreadEmailCount> GetUnreadCountAsync(long mailUserId)
        {
            try
            {
                // Count the unread emails from the database
                var unreadCount = await _context.Inboxes
                    .CountAsync(x => x.mailuserid == mailUserId && !x.isread && !x.isdeleted && !x.istrash);

                // Return the count wrapped in the UnreadEmailCount model
                return new unreadEmailCount
                {
                    UnreadCount = unreadCount
                };
            }
            catch (Exception ex)
            {
                // Proper exception handling with a detailed message
                throw new Exception($"Error retrieving unread count for user ID {mailUserId}: {ex.Message}", ex);
            }
        }
        public async Task<bool> MarkEmailAsStarred(string inboxId)
        {
            try
            {
                var email = await _context.Inboxes.FirstOrDefaultAsync
                    (x => x.messageid == inboxId);
                if (email == null) return false;
                email.isstarred = !email.isstarred; // Toggle starred status
                await _context.SaveChangesAsync();
                return true;
            }
            catch (Exception ex)
            {
                // Log the exception if you have logging configured
                throw new Exception($"Error marking email as starred: {ex.Message}");
            }
        }
        public async Task<bool> MarkEmailAsImportant(long inboxId)
        {
            try
            {
                var email = await _context.Inboxes.FindAsync(inboxId);
                if (email == null) return false;
                email.isimportant = !email.isimportant; // Toggle important status
                await _context.SaveChangesAsync();
                return true;
            }
            catch (Exception ex)
            {
                // Log the exception if you have logging configured
                throw new Exception($"Error marking email as important: {ex.Message}");
            }
        }
        public async Task<bool> DeleteEmail(string MessageId)
        {
            try
            {
                var email = await _context.Inboxes.FirstOrDefaultAsync
                    (x => x.messageid == MessageId);
                if (email == null) return false;
                email.isdeleted = true; // Soft delete
                await _context.SaveChangesAsync();
                return true;
            }
            catch (Exception ex)
            {
                // Log the exception if you have logging configured
                throw new Exception($"Error deleting email: {ex.Message}");
            }
        }


    }
}
