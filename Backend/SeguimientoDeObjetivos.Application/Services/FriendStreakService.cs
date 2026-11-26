using Application.DTOs.FriendStreaks;
using Application.Interfaces;
using Application.Interfaces.Repositories;
using Application.Interfaces.Services;
using Domain.Entities;
using Domain.Enums;
using Domain.Exceptions;

namespace Application.Services
{
    public class FriendStreakService : IFriendStreakService
    {
        private readonly IFriendStreakInvitationRepository _invitationRepository;
        private readonly IFriendStreakRepository _friendStreakRepository;
        private readonly IFollowRepository _followRepository;
        private readonly IUserRepository _userRepository;
        private readonly ITaskRepository _taskRepository;
        private readonly ITaskCompletionRepository _completionRepository;
        private readonly IUnitOfWork _unitOfWork;
        private readonly IAppClock _appClock;
        private readonly IUserSettingRepository _userSettingRepository;

        public FriendStreakService(
            IFriendStreakInvitationRepository invitationRepository,
            IFriendStreakRepository friendStreakRepository,
            IFollowRepository followRepository,
            IUserRepository userRepository,
            ITaskRepository taskRepository,
            ITaskCompletionRepository completionRepository,
            IUnitOfWork unitOfWork,
            IAppClock appClock,
            IUserSettingRepository userSettingRepository)
        {
            _userSettingRepository = userSettingRepository;
            _invitationRepository = invitationRepository;
            _friendStreakRepository = friendStreakRepository;
            _followRepository = followRepository;
            _userRepository = userRepository;
            _taskRepository = taskRepository;
            _completionRepository = completionRepository;
            _unitOfWork = unitOfWork;
            _appClock = appClock;
        }

        public async Task<IEnumerable<FriendStreakInvitationDto>> GetReceivedInvitationsAsync(int userId)
        {
            var invitations = await _invitationRepository.GetReceivedAsync(userId);
            return invitations.Select(ToDto);
        }

        public async Task<IEnumerable<FriendStreakInvitationDto>> GetSentInvitationsAsync(int userId)
        {
            var invitations = await _invitationRepository.GetSentAsync(userId);
            return invitations.Select(ToDto);
        }

        public async Task<FriendStreakInvitationDto> InviteAsync(int fromUserId, CreateFriendStreakInvitationDto dto)
        {
            if (fromUserId == dto.ToUserId)
                throw new BusinessRuleException("No puedes invitarte a ti mismo.");

            var targetUser = await _userRepository.GetByIdAsync(dto.ToUserId);
            if (targetUser is null) throw new NotFoundException("User", dto.ToUserId);

            var alreadyFollowing = await _followRepository.GetAsync(fromUserId, dto.ToUserId);
            if (alreadyFollowing is null)
                throw new BusinessRuleException("Solo puedes invitar a racha compartida a alguien que ya sigues.");

            var existingPair = await _friendStreakRepository.GetAsync(fromUserId, dto.ToUserId);
            if (existingPair is not null)
                throw new BusinessRuleException("Ya tienes una racha compartida con este usuario.");

            var existingInvitation = await _invitationRepository.GetPendingBetweenAsync(fromUserId, dto.ToUserId);
            if (existingInvitation is not null)
                throw new BusinessRuleException("Ya existe una invitación pendiente con este usuario.");

            var invitation = new FriendStreakInvitation
            {
                FromUserId = fromUserId,
                ToUserId = dto.ToUserId
            };

            var created = await _invitationRepository.CreateAsync(invitation);
            await _unitOfWork.SaveChangesAsync();

            var fromUser = await _userRepository.GetByIdAsync(fromUserId);
            created.FromUser = fromUser!;
            return ToDto(created);
        }

        public async Task<FriendStreakDto> AcceptAsync(int invitationId, int currentUserId)
        {
            var invitation = await _invitationRepository.GetByIdAsync(invitationId);
            if (invitation is null) throw new NotFoundException("FriendStreakInvitation", invitationId);
            if (invitation.ToUserId != currentUserId)
                throw new BusinessRuleException("Esta invitación no es tuya.");
            if (invitation.Status != "Pending")
                throw new BusinessRuleException("Esta invitación ya fue respondida.");

            invitation.Status = "Accepted";
            await _invitationRepository.UpdateAsync(invitation);

            var friendStreak = new FriendStreak
            {
                UserAId = invitation.FromUserId,
                UserBId = invitation.ToUserId
            };
            var created = await _friendStreakRepository.CreateAsync(friendStreak);
            await _unitOfWork.SaveChangesAsync();

            return await ToFriendStreakDtoAsync(created, currentUserId);
        }

        public async Task RejectAsync(int invitationId, int currentUserId)
        {
            var invitation = await _invitationRepository.GetByIdAsync(invitationId);
            if (invitation is null) throw new NotFoundException("FriendStreakInvitation", invitationId);
            if (invitation.ToUserId != currentUserId)
                throw new BusinessRuleException("Esta invitación no es tuya.");
            if (invitation.Status != "Pending")
                throw new BusinessRuleException("Esta invitación ya fue respondida.");

            invitation.Status = "Rejected";
            await _invitationRepository.UpdateAsync(invitation);
            await _unitOfWork.SaveChangesAsync();
        }

        public async Task<IEnumerable<FriendStreakDto>> GetForUserAsync(int userId)
        {
            var friendStreaks = await _friendStreakRepository.GetForUserAsync(userId);
            var result = new List<FriendStreakDto>();
            foreach (var fs in friendStreaks)
            {
                result.Add(await ToFriendStreakDtoAsync(fs, userId));
            }
            return result;
        }

        private async Task<FriendStreakDto> ToFriendStreakDtoAsync(FriendStreak fs, int currentUserId)
        {
            var partnerId = fs.UserAId == currentUserId ? fs.UserBId : fs.UserAId;
            var partner = (fs.UserAId == currentUserId ? fs.UserB : fs.UserA)
                ?? await _userRepository.GetByIdAsync(partnerId);

            var streak = await ComputeSharedStreakAsync(currentUserId, partnerId);

            return new FriendStreakDto
            {
                Id = fs.Id,
                PartnerId = partnerId,
                PartnerUsername = partner?.Username ?? string.Empty,
                PartnerName = partner?.Name ?? string.Empty,
                PartnerProfilePhotoUrl = partner?.ProfilePhotoUrl,
                CurrentStreak = streak,
                CreatedAt = fs.CreatedAt
            };
        }

        private async Task<int> ComputeSharedStreakAsync(int userAId, int userBId)
        {
            var tasksA = await _taskRepository.GetByUserIdAsync(userAId);
            var tasksB = await _taskRepository.GetByUserIdAsync(userBId);

            var daysA = CompletedDays(tasksA, await _completionRepository.GetByUserIdAsync(userAId));
            var daysB = CompletedDays(tasksB, await _completionRepository.GetByUserIdAsync(userBId));

            // DateTime.Today aca era la hora del servidor (UTC en Azure), no la de
            // ninguno de los dos usuarios; usamos IAppClock para que coincida con el
            // mismo "hoy" que ya usa BadgeAwardService.
            //
            // La racha es de los dos, pero "si hoy ya cuenta" se mira desde quien la
            // esta viendo (userAId): es su pantalla y su dia.
            var zona = (await _userSettingRepository.GetByUserIdAsync(userAId))?.TimeZone;
            var today = _appClock.TodayIn(zona);
            var cursor = today;
            if (!(daysA.Contains(today) && daysB.Contains(today)))
            {
                cursor = today.AddDays(-1);
            }

            var streak = 0;
            while (daysA.Contains(cursor) && daysB.Contains(cursor))
            {
                streak++;
                cursor = cursor.AddDays(-1);
            }
            return streak;
        }

        // Tiene que coincidir con el criterio de la racha individual del dashboard:
        // las recurrentes aportan cada dia registrado en TaskCompletions, y las de un
        // solo dia su propia ScheduledDate cuando estan completadas. Leer solo el
        // Status dejaba a las recurrentes aportando un unico dia, y la racha
        // compartida se cortaba sola aunque ambos hubieran cumplido.
        private static HashSet<DateTime> CompletedDays(
            IEnumerable<TaskItem> tasks,
            IEnumerable<TaskCompletion> completions)
        {
            var dias = completions.Select(c => c.Date.Date).ToHashSet();

            foreach (var t in tasks.Where(t => !t.IsRecurring && t.Status == TaskItemStatus.Completed))
                dias.Add(t.ScheduledDate.Date);

            return dias;
        }

        private static FriendStreakInvitationDto ToDto(FriendStreakInvitation i) => new()
        {
            Id = i.Id,
            FromUserId = i.FromUserId,
            FromUsername = i.FromUser?.Username ?? string.Empty,
            FromName = i.FromUser?.Name ?? string.Empty,
            FromProfilePhotoUrl = i.FromUser?.ProfilePhotoUrl,
            ToUserId = i.ToUserId,
            Status = i.Status,
            CreatedAt = i.CreatedAt
        };
    }
}
