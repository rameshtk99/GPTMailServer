using System.Data;
using GPTMailServer.Models.ViewModel;
using GPTMailServer.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MimeKit;
using Npgsql;
using Org.BouncyCastle.Asn1.X509;
using static GPTMailServer.Models.Helper;
using static GPTMailServer.Models.MailDbModel;
using static GPTMailServer.Models.ViewModel.AccountViewModel;

namespace GPTMailServer.Data.Repo
{
    public class AccountDB
    {
        private readonly MailDbContext _context;
        private readonly Encryption _encryption;
        private readonly IConfiguration _config;
        public AccountDB(MailDbContext context, Encryption encryption, IConfiguration config)
        {
            _context = context;
            _encryption = encryption;
            _config = config;
        }

        public async Task<string> getDomain()
        {
            var domain = _config["SMTP:Domain"];
            if (string.IsNullOrEmpty(domain))
            {
                throw new ArgumentNullException("Domain is not configured");
            }
            return await Task.FromResult(domain ?? string.Empty);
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

        public async Task<List<InBoxViewModel>> GetInbox(long mailUserId)
        {
            try
            {
                var inboxItems = await _context.Inboxes
                    .Where(x => x.mailuserid == mailUserId && x.isdeleted == false && x.istrash == false)
                    .OrderByDescending(x => x.receivedat)
                    .Select(x => new InBoxViewModel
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
        public async Task<List<InBoxViewModel>> GetTrashbox(long mailUserId)
        {
            try
            {
                var inboxItems = await _context.Inboxes
                    .Where(x => x.mailuserid == mailUserId && x.isdeleted == false && x.istrash == true)
                    .OrderByDescending(x => x.receivedat)
                    .Select(x => new InBoxViewModel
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
        public async Task<List<InBoxViewModel>> GetStarredBox(long mailUserId)
        {
            try
            {
                var inboxItems = await _context.Inboxes
                    .Where(x => x.mailuserid == mailUserId && x.isdeleted == false && x.istrash == false && x.isstarred == true)
                    .OrderByDescending(x => x.receivedat)
                    .Select(x => new InBoxViewModel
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

        public async Task<List<SentBoxViewModel>> GetSentBox(long mailUserId)
        {
            try
            {
                var sentItems = await _context.SentBoxs
                    .Where(x => x.mailuserid == mailUserId)
                    .OrderByDescending(x => x.sentat)
                    .Select(x => new SentBoxViewModel
                    {
                        MessageId = x.messageid,
                        Subject = x.subject,
                        BodySnippet = x.body != null ?
                            x.body.Length > 0 ?
                                x.body.Substring(0, Math.Min(100, x.body.Length)) :
                            null :
                        null,
                        SentAt = x.sentat,
                        Headers = x.headers,
                        IsStarred = x.isstarred,
                        IsImportant = x.isimportant,
                        HasAttachments = x.hasattachments,
                        DeliveryStatus = x.deliverystatus,
                        Recipients = x.Recipients.Select(r => new SentBoxRecipientViewModel
                        {
                            Email = r.email,
                            Name = r.name,
                            Type = r.type,
                            DeliveryStatus = r.deliverystatus,
                            ReadReceipt = r.readreceipt,
                            ReadAt = r.readat
                        }).ToList(),
                        Attachments = x.Attachments.Select(a => new SentBoxAttachmentViewModel
                        {
                            FileName = a.filename,
                            FilePath = a.filepath,
                            FileSize = a.filesize,
                            ContentType = a.contenttype,
                            DownloadCount = a.downloadcount,
                            IsInline = a.isinline
                        }).ToList()
                    })
                    .ToListAsync();

                return sentItems;
            }
            catch (Exception ex)
            {
                // Log the exception if you have logging configured
                throw new Exception($"Error retrieving sent items: {ex.Message}");
            }
        }
		public async Task<SentBoxViewModel> GetSendMessage(string messageid, long mailUserId)
		{
			try
			{
                //var sentItem = await _context.SentBoxs
                //    .Where(x => x.messageid == messageid && x.mailuserid == mailUserId)
                //    .FirstOrDefaultAsync();


                var sentItem = await _context.SentBoxs
                    .Include(s => s.Recipients)
                    .Include(s => s.Attachments)
                    .FirstOrDefaultAsync(x => x.messageid == messageid && x.mailuserid == mailUserId);

                if (sentItem == null)
                {
                    throw new KeyNotFoundException($"Email with ID {messageid} not found");
                }

                return new SentBoxViewModel
				{
					MessageId = sentItem.messageid,
					Subject = sentItem.subject,
					BodySnippet = sentItem.body,
					SentAt = sentItem.sentat,
					Headers = sentItem.headers ?? new Dictionary<string, string>(),
					IsStarred = sentItem.isstarred,
					IsImportant = sentItem.isimportant,
					HasAttachments = sentItem.hasattachments,
					DeliveryStatus = sentItem.deliverystatus,
					Recipients = sentItem.Recipients?.Select(r => new SentBoxRecipientViewModel
					{
						Email = r.email,
						Name = r.name,
						Type = r.type,
						DeliveryStatus = r.deliverystatus,
						ReadReceipt = r.readreceipt,
						ReadAt = r.readat
					}).ToList() ?? new List<SentBoxRecipientViewModel>(),
					Attachments = sentItem.Attachments?.Select(a => new SentBoxAttachmentViewModel
					{
						FileName = a.filename,
						FilePath = a.filepath,
						FileSize = a.filesize,
						ContentType = a.contenttype,
						DownloadCount = a.downloadcount,
						IsInline = a.isinline
					}).ToList() ?? new List<SentBoxAttachmentViewModel>()
				};
			}
			catch (Exception ex)
			{
				// Log the exception if you have logging configured
				throw new Exception($"Error retrieving sent items: {ex.Message}");
			}
		}


		public async Task<InBoxViewModel> GetEmailDetail(string MessageId, long userId)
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

                return new InBoxViewModel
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
                    Attachments = email.attachments.Select(a => new AccountViewModel.InBoxViewModel.AttachmentViewModel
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

        public async Task<long> SaveSentMailintoDB(MimeMessage message, string email)
        { 
            var userData = await GetUserData(email);
            if (userData.MailUserId == null)
            {
                Console.WriteLine($"User not found for email: {email}");
                return 0;
            }
            var userId = (long)userData.MailUserId;
            // Check if the message is already in the database
            var existingMessage = await _context.SentBoxs
                .FirstOrDefaultAsync(x => x.messageid == message.MessageId && x.mailuserid == userData.MailUserId);
            if (existingMessage != null)
            {
                return existingMessage.sentboxid;
            }
            // Create a new SentBox entry
            var sentMail = new SentBox
            {
                subject = message.Subject,
                body = message.TextBody ?? message.HtmlBody,
                sentat = message.Date.UtcDateTime,
                messageid = message.MessageId,
                inreplyto = message.InReplyTo,
                threadid = message.MessageId, 
                hasattachments = message.Attachments.Any(),
                mailuserid =  userId,
                deliverystatus = "P",
                headers = message.Headers.ToDictionary(h => h.Field, h => h.Value)

            };

            // Process recipients
            sentMail.Recipients = new List<SentBoxRecipient>();

            // Add To recipients
            foreach (var to in message.To.Mailboxes)
            {
                sentMail.Recipients.Add(new SentBoxRecipient
                {
                    email = to.Address,
                    name = to.Name,
                    type = "to",
                    deliverystatus = "pending"
                });
            }

            // Add CC recipients
            foreach (var cc in message.Cc.Mailboxes)
            {
                sentMail.Recipients.Add(new SentBoxRecipient
                {
                    email = cc.Address,
                    name = cc.Name,
                    type = "cc",
                    deliverystatus = "pending"
                });
            }

            // Add BCC recipients (if any)
            foreach (var bcc in message.Bcc.Mailboxes)
            {
                sentMail.Recipients.Add(new SentBoxRecipient
                {
                    email = bcc.Address,
                    name = bcc.Name,
                    type = "bcc",
                    deliverystatus = "pending"
                });
            }

            // Process attachments if any
            if (message.Attachments.Any())
            {
                sentMail.Attachments = new List<SentBoxAttachment>();
                var folder = _config["FileLocation:Sent"];
                if (string.IsNullOrEmpty(folder))
                {
                    Console.WriteLine("File location for Sent is not configured.");
                    return 0;
                }
                var emailFolder = Path.Combine(folder, message.MessageId);
                Directory.CreateDirectory(emailFolder);

                foreach (var attachment in message.Attachments)
                {
                    var fileName = attachment.ContentDisposition?.FileName ?? attachment.ContentType.Name;
                    var filepath = Path.Combine(emailFolder, fileName);
                    if (File.Exists(filepath))
                    {
                        fileName = $"{Path.GetFileNameWithoutExtension(fileName)}_{ Guid.NewGuid()}{ Path.GetExtension(fileName)}";
                        filepath = Path.Combine(emailFolder, fileName);
                    }


                    if (attachment is MimePart mimePart)
                    {
                        // this code save the file into disk
                        using (var stream = File.Create(filepath))
                        {
                            await mimePart.Content.DecodeToAsync(stream);
                        }
                        var fileInfo = new FileInfo(filepath);

                        // this code save the file info in database.
                        sentMail.Attachments.Add(new SentBoxAttachment
                        {
                            filename = fileName,
                            contenttype = mimePart.ContentType.MimeType,
                            filesize = fileInfo.Length,
                            isinline = !attachment.IsAttachment,
                            contentid = mimePart.ContentId,
                            filepath = filepath
                        });
                    }
                    else
                    {
                        Console.WriteLine($"Attachment {fileName} is not a MimePart (possibly embedded).");
                    }
                }
            }

            // Save to database
            // using Entity Framework Core
            using (var transaction = await _context.Database.BeginTransactionAsync(
                    System.Data.IsolationLevel.ReadCommitted))
            try
            {
                await _context.SentBoxs.AddAsync(sentMail);
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
                return sentMail.sentboxid;
                //return SentBoxs;
                }
            catch (DbUpdateException ex)
            {
                    Console.WriteLine($"Error saving email to database: {ex.Message}");
                    await transaction.RollbackAsync();
                    return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Unexpected error: {ex.Message}");
                await transaction.RollbackAsync();
                return 0;
            }
        }

        public async Task<FileStreamResult> GetAttachment(string messageid, string filename, long userid)
        {
            // Validate inputs
            long sentboxid = await GetSentBoxId(messageid, userid);
            if(sentboxid == 0 || filename == null)
            {
                throw new KeyNotFoundException($"Email with ID {messageid} not found for user ID {userid}");
            }

            try
            {
                var attachment = await _context.SentBoxAttachments
                    .FirstOrDefaultAsync(x => x.filename == filename && x.sentboxid == sentboxid);
                if (attachment == null)
                {
                    throw new KeyNotFoundException($"Attachment with filename {filename} not found");
                }
                // Return the file path or stream
                var fullPath = attachment.filepath;
                if (!System.IO.File.Exists(fullPath))
                {
                    throw new FileNotFoundException($"File not found on server.");
                }
                // You can return the file path or stream as needed
                var memory = new MemoryStream(await System.IO.File.ReadAllBytesAsync(fullPath));
                var contentType = "application/octet-stream";

                return new FileStreamResult(memory, contentType)
                {
                    FileDownloadName = filename
                };


            }
            catch (Exception ex)
            {
                // Log the exception if you have logging configured
                throw new Exception($"Error retrieving attachment: {ex.Message}");
            }
        }
        public async Task<bool> DeleteSentEmail(string messageid)
        {
            try
            {
                var email = await _context.SentBoxs.FirstOrDefaultAsync
                    (x => x.messageid == messageid);
                if (email == null) return false;
                //email.isdeleted = true; // Soft delete
                await _context.SaveChangesAsync();
                return true;
            }
            catch (Exception ex)
            {
                // Log the exception if you have logging configured
                throw new Exception($"Error deleting email: {ex.Message}");
            }
        }
        public async Task<long> GetSentBoxId(string messageid, long userid)
        {
            try
            {
                var email = await _context.SentBoxs.FirstOrDefaultAsync
                    (x => x.messageid == messageid && x.mailuserid == userid);
                if (email == null) return 0;
                return email.sentboxid;
            }
            catch (Exception ex)
            {
                // Log the exception if you have logging configured
                throw new Exception($"Error retrieving SentBoxId: {ex.Message}");
            }
        }

        public async Task UpdateDeliveryReport(long isSaved, string email)
        {
            try
            {
                using var transaction = await _context.Database.BeginTransactionAsync();

                var recipient = await _context.SentBoxRecipients.FirstOrDefaultAsync
                                           (x => x.sentboxid == isSaved && x.email == email);
                if (recipient != null)
                {
                    recipient.deliverystatus = "sent";
                }
                
                var sentBox = await _context.SentBoxs.FirstOrDefaultAsync
                                            (x => x.sentboxid == isSaved);
                if (sentBox != null)
                {
                    sentBox.deliverystatus = "sent";
                }
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

            }
            catch (Exception ex)
            {
                // Log the exception if you have logging configured
                Console.WriteLine($"Error updating delivery report: {ex.Message}");
                //throw new Exception($"Error marking email as read: {ex.Message}");
            }
        }
    }
}
