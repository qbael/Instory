import type { Post } from '@/types';
import { useState, memo } from 'react';
import { PostDetailModal } from './PostDetailModal';
import { Heart, MessageCircle } from 'lucide-react';


interface PostGridProps {
  posts: Post[];    
  onLikeToggle?: (postId: number) => void;
  onCommentAdded?: (postId: number) => void;
  onDeleted?: (postId: number) => void;
}

const PostGrid = memo(function PostGrid({ 
  posts,   
  onLikeToggle,
  onCommentAdded,
  onDeleted
}: PostGridProps) {
  const [selectedPost, setSelectedPost] = useState<Post | null>(null);

  return (
    <>
      <div className="grid grid-cols-3 gap-1">
        {posts.map((post) => (
          <div
            key={post.id}
            onClick={() => setSelectedPost(post)}
            className="group relative aspect-square overflow-hidden rounded bg-border cursor-pointer"
          >
            {post.images?.[0]?.imageUrl ? (
              <img
                src={post.images[0].imageUrl}
                alt=""
                loading="lazy"
                className="h-full w-full object-cover"
              />
            ) : (
              <div className="flex h-full w-full items-center justify-center bg-bg p-2">
                <p className="line-clamp-3 text-center text-xs text-text-secondary">
                  {post.content}
                </p>
              </div>
            )}
            <div className="absolute inset-0 flex items-center justify-center gap-4 bg-black/40 opacity-0 transition-opacity group-hover:opacity-100">
              <span className="flex items-center gap-1.5 text-sm font-bold text-white">
                <Heart className="h-5 w-5 fill-white" /> {post.likesCount}
              </span>
              <span className="flex items-center gap-1.5 text-sm font-bold text-white">
                <MessageCircle className="h-5 w-5 fill-white" />{' '}
                {post.commentsCount}
              </span>
            </div>
          </div>
        ))}
      </div>

      {selectedPost && (
        <PostDetailModal
          post={selectedPost}
          isLiked={selectedPost.isLiked} 
          onClose={() => setSelectedPost(null)}
          onLikeToggle={() => onLikeToggle?.(selectedPost.id)}
          onCommentAdded={onCommentAdded}
          onDeleted={() => {
            onDeleted?.(selectedPost.id);
            setSelectedPost(null);
          }}
        />
      )}
    </>
  );
});

export default PostGrid;
