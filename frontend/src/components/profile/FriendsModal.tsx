import { useEffect, useState } from 'react';
import { Link } from 'react-router';
import { Avatar } from '@/components/ui/Avatar';
import { Modal } from '@/components/ui/Modal';
import { Spinner } from '@/components/ui/Spinner';
import { userService } from '@/services/userService';
import type { Friend } from '@/types/chat';

interface FriendsModalProps {
  userId: number;
  onClose: () => void;
}

export function FriendsModal({ userId, onClose }: FriendsModalProps) {
  const [friends, setFriends] = useState<Friend[] | null>(null);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    let active = true;
    userService
      .getFriends(userId)
      .then(({ data }) => active && setFriends(data))
      .catch(() => active && setFailed(true));
    return () => {
      active = false;
    };
  }, [userId]);

  return (
    <Modal isOpen onClose={onClose} title="Bạn bè" size="sm">
      <div className="max-h-[60vh] overflow-y-auto p-2">
        {failed ? (
          <p className="py-10 text-center text-sm text-text-secondary">
            Không tải được danh sách bạn bè. Vui lòng thử lại.
          </p>
        ) : !friends ? (
          <div className="flex justify-center py-10">
            <Spinner />
          </div>
        ) : friends.length === 0 ? (
          <p className="py-10 text-center text-sm text-text-secondary">Chưa có bạn bè</p>
        ) : (
          friends.map((friend) => (
            <Link
              key={friend.id}
              to={`/profile/${friend.userName}`}
              onClick={onClose}
              className="flex items-center gap-3 rounded-lg px-3 py-2 text-text-primary no-underline transition-colors hover:bg-border/30"
            >
              <Avatar src={friend.avatarUrl} alt={friend.fullName ?? friend.userName ?? ''} />
              <div className="min-w-0">
                <p className="truncate text-sm font-semibold">{friend.userName}</p>
                {friend.fullName && (
                  <p className="truncate text-sm text-text-secondary">{friend.fullName}</p>
                )}
              </div>
            </Link>
          ))
        )}
      </div>
    </Modal>
  );
}
